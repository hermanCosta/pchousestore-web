using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PcHouseStore.Infrastructure.Persistence;

#nullable disable

namespace PcHouseStore.Infrastructure.Persistence.Migrations;

[DbContext(typeof(PcHouseStoreDbContext))]
[Migration("20261217040000_AllowFinalDepositRefundSettlement")]
public partial class AllowFinalDepositRefundSettlement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION validate_payment_transaction_final_state()
                        RETURNS trigger LANGUAGE plpgsql AS $payment$
                        DECLARE
                            affected_id bigint;
                            payment_row payment_transaction%ROWTYPE;
                            original_payment_row payment_transaction%ROWTYPE;
                            allocation_count integer;
                            allocation_total numeric(19,2);
                            allocation_row record;
                            original_allocation record;
                            target_shop_id bigint;
                            target_company_id bigint;
                            target_status text;
                            target_technical_outcome text;
                            shop_is_active boolean;
                            employee_is_active boolean;
                            cash_received_total numeric(19,2);
                            cash_applied_total numeric(19,2);
                            all_allocations_cash boolean;
                            refundable_amount numeric(19,2);
                            reserved_refund_amount numeric(19,2);
                            deposit_available_held numeric(19,2);
                            pending_deposit_refunds numeric(19,2);
                        BEGIN
                            IF TG_TABLE_NAME = 'payment_transaction' THEN
                                IF TG_OP = 'DELETE' THEN affected_id := OLD.id; ELSE affected_id := NEW.id; END IF;
                            ELSE
                                IF TG_OP = 'DELETE' THEN affected_id := OLD.payment_transaction_id; ELSE affected_id := NEW.payment_transaction_id; END IF;
                            END IF;
            
                            SELECT * INTO payment_row
                            FROM payment_transaction
                            WHERE id = affected_id
                            FOR UPDATE;
                            IF NOT FOUND THEN RETURN NULL; END IF;
            
                            IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND') THEN
                                SELECT * INTO original_payment_row
                                FROM payment_transaction
                                WHERE id = payment_row.original_transaction_id
                                FOR UPDATE;
            
                                IF NOT FOUND
                                   OR original_payment_row.company_id <> payment_row.company_id
                                   OR original_payment_row.currency_code <> payment_row.currency_code
                                   OR (payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                       AND original_payment_row.status <> 'SETTLED') THEN
                                    RAISE EXCEPTION 'refund_requires_settled_original_transaction'
                                        USING ERRCODE = 'check_violation';
                                END IF;
            
                                IF payment_row.kind = 'REFUND' THEN
                                    IF original_payment_row.kind <> 'PAYMENT'
                                       OR original_payment_row.sale_id IS DISTINCT FROM payment_row.sale_id
                                       OR original_payment_row.service_order_id IS DISTINCT FROM payment_row.service_order_id
                                       OR payment_row.service_deposit_id IS NOT NULL THEN
                                        RAISE EXCEPTION 'refund_original_target_mismatch'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF payment_row.sale_id IS NOT NULL THEN
                                        SELECT shop_id, company_id, status
                                        INTO target_shop_id, target_company_id, target_status
                                        FROM sale WHERE id = payment_row.sale_id;
                                    ELSE
                                        SELECT shop_id, company_id, status, technical_outcome
                                        INTO target_shop_id, target_company_id, target_status, target_technical_outcome
                                        FROM service_order WHERE id = payment_row.service_order_id;
                                    END IF;
                                ELSE
                                    IF original_payment_row.kind <> 'DEPOSIT_RECEIPT'
                                       OR original_payment_row.service_deposit_id IS DISTINCT FROM payment_row.service_deposit_id
                                       OR payment_row.sale_id IS NOT NULL
                                       OR payment_row.service_order_id IS NOT NULL THEN
                                        RAISE EXCEPTION 'deposit_refund_original_target_mismatch'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    SELECT shop_id, company_id, status
                                    INTO target_shop_id, target_company_id, target_status
                                    FROM service_deposit WHERE id = payment_row.service_deposit_id;
                                END IF;
                            ELSIF payment_row.kind = 'PAYMENT' AND payment_row.sale_id IS NOT NULL THEN
                                SELECT shop_id, company_id, status
                                INTO target_shop_id, target_company_id, target_status
                                FROM sale WHERE id = payment_row.sale_id;
                            ELSIF payment_row.kind = 'PAYMENT' AND payment_row.service_order_id IS NOT NULL THEN
                                SELECT shop_id, company_id, status
                                INTO target_shop_id, target_company_id, target_status
                                FROM service_order WHERE id = payment_row.service_order_id;
                            ELSIF payment_row.kind = 'DEPOSIT_RECEIPT' AND payment_row.service_deposit_id IS NOT NULL THEN
                                SELECT shop_id, company_id, status
                                INTO target_shop_id, target_company_id, target_status
                                FROM service_deposit WHERE id = payment_row.service_deposit_id;
                            ELSE
                                RAISE EXCEPTION 'payment_transaction_target_kind_mismatch'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            IF target_company_id IS DISTINCT FROM payment_row.company_id
                               OR (TG_TABLE_NAME = 'payment_transaction' AND TG_OP = 'INSERT'
                                   AND target_shop_id IS DISTINCT FROM payment_row.shop_id) THEN
                                RAISE EXCEPTION 'payment_transaction_target_scope_mismatch'
                                    USING ERRCODE = 'foreign_key_violation';
                            END IF;
            
                            IF TG_TABLE_NAME = 'payment_transaction' AND TG_OP = 'INSERT' THEN
                                SELECT is_active INTO shop_is_active
                                FROM shop WHERE id = payment_row.shop_id AND company_id = payment_row.company_id;
                                SELECT is_active INTO employee_is_active
                                FROM employee WHERE id = payment_row.employee_id AND company_id = payment_row.company_id;
                                IF NOT COALESCE(shop_is_active, FALSE) OR NOT COALESCE(employee_is_active, FALSE) THEN
                                    RAISE EXCEPTION 'payment_transaction_actor_or_shop_inactive'
                                        USING ERRCODE = 'check_violation';
                                END IF;
                            END IF;
            
                            IF payment_row.kind = 'PAYMENT' AND target_status = 'CANCELLED' THEN
                                RAISE EXCEPTION 'payment_target_is_not_payable'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'DEPOSIT_RECEIPT' AND target_status = 'CLOSED' THEN
                                RAISE EXCEPTION 'deposit_target_is_closed'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'REFUND' AND payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                  AND payment_row.sale_id IS NOT NULL AND target_status = 'CANCELLED' THEN
                                RAISE EXCEPTION 'sale_refund_target_is_cancelled'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'REFUND' AND payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                  AND payment_row.service_order_id IS NOT NULL
                                  AND (target_status NOT IN ('NOT_FIXED', 'PICKED')
                                       OR target_technical_outcome IS DISTINCT FROM 'NOT_FIXED') THEN
                                RAISE EXCEPTION 'service_order_refund_requires_not_fixed_outcome'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'DEPOSIT_REFUND'
                                  AND payment_row.status IN ('PENDING', 'REVERSED')
                                  AND target_status = 'CLOSED' THEN
                                RAISE EXCEPTION 'deposit_refund_target_is_closed'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            SELECT COUNT(*), COALESCE(SUM(amount_applied), 0)
                            INTO allocation_count, allocation_total
                            FROM payment_allocation
                            WHERE payment_transaction_id = affected_id;
            
                            IF allocation_count = 0 OR allocation_total <> payment_row.amount_applied THEN
                                RAISE EXCEPTION 'payment_allocation_total_mismatch'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND')
                               AND payment_row.cash_rounding_adjustment <> 0 THEN
                                RAISE EXCEPTION 'refund_cash_rounding_not_supported'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            IF payment_row.cash_rounding_adjustment <> 0 AND EXISTS (
                                SELECT 1
                                FROM payment_allocation pa
                                JOIN payment_method pm ON pm.id = pa.payment_method_id
                                WHERE pa.payment_transaction_id = affected_id AND pm.code <> 'CASH'
                            ) THEN
                                RAISE EXCEPTION 'cash_rounding_requires_cash_only_tender'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            FOR allocation_row IN
                                SELECT pa.*, pm.code AS method_code, pm.is_active,
                                       COALESCE(spm.enabled, FALSE) AS shop_enabled
                                FROM payment_allocation pa
                                JOIN payment_method pm ON pm.id = pa.payment_method_id
                                LEFT JOIN shop_payment_method spm
                                  ON spm.shop_id = payment_row.shop_id
                                 AND spm.payment_method_id = pa.payment_method_id
                                WHERE pa.payment_transaction_id = affected_id
                                ORDER BY pa.id
                            LOOP
                                IF NOT allocation_row.is_active THEN
                                    RAISE EXCEPTION 'payment_method_inactive'
                                        USING ERRCODE = 'check_violation';
                                END IF;
            
                                IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND') THEN
                                    IF allocation_row.original_payment_allocation_id IS NULL
                                       OR allocation_row.amount_tendered IS NOT NULL
                                       OR allocation_row.change_amount IS NOT NULL THEN
                                        RAISE EXCEPTION 'invalid_refund_allocation_shape'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    SELECT original_pa.id,
                                           original_pa.payment_transaction_id,
                                           original_pa.payment_method_id,
                                           original_pa.amount_applied,
                                           original_pa.amount_tendered,
                                           original_pa.change_amount,
                                           original_pm.code AS method_code
                                    INTO original_allocation
                                    FROM payment_allocation original_pa
                                    JOIN payment_method original_pm ON original_pm.id = original_pa.payment_method_id
                                    WHERE original_pa.id = allocation_row.original_payment_allocation_id
                                    FOR UPDATE OF original_pa;
            
                                    IF NOT FOUND THEN
                                        RAISE EXCEPTION 'refund_allocation_must_reference_original_tender'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                    IF original_allocation.payment_transaction_id <> original_payment_row.id
                                       OR original_allocation.payment_method_id <> allocation_row.payment_method_id
                                       OR original_allocation.method_code <> allocation_row.method_code THEN
                                        RAISE EXCEPTION 'refund_allocation_must_reference_original_tender'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF allocation_row.method_code = 'CASH' THEN
                                        IF original_allocation.amount_tendered IS NULL
                                           OR original_allocation.change_amount IS NULL THEN
                                            RAISE EXCEPTION 'original_cash_allocation_is_invalid'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSIF allocation_row.method_code <> 'CARD' THEN
                                        RAISE EXCEPTION 'unsupported_refund_payment_method'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                    refundable_amount := CASE
                                        WHEN allocation_row.method_code = 'CASH'
                                            THEN original_allocation.amount_tendered - original_allocation.change_amount
                                        ELSE original_allocation.amount_applied
                                    END;
            
                                    IF payment_row.status IN ('PENDING', 'FAILED', 'VOIDED') THEN
                                        IF allocation_row.cash_paid_out IS NOT NULL
                                           OR allocation_row.card_refunded_amount IS NOT NULL THEN
                                            RAISE EXCEPTION 'pending_refund_cannot_have_actual_payout'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSIF payment_row.status IN ('SETTLED', 'REVERSED') THEN
                                        IF allocation_row.method_code = 'CASH'
                                           AND (allocation_row.cash_paid_out IS DISTINCT FROM allocation_row.amount_applied
                                                OR allocation_row.card_refunded_amount IS NOT NULL) THEN
                                            RAISE EXCEPTION 'settled_cash_refund_requires_exact_cash_payout'
                                                USING ERRCODE = 'check_violation';
                                        ELSIF allocation_row.method_code = 'CARD'
                                           AND (allocation_row.card_refunded_amount IS DISTINCT FROM allocation_row.amount_applied
                                                OR allocation_row.cash_paid_out IS NOT NULL
                                                OR NULLIF(btrim(allocation_row.provider_reference), '') IS NULL) THEN
                                            RAISE EXCEPTION 'settled_card_refund_requires_exact_card_payout_and_reference'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    END IF;
            
                                    SELECT COALESCE(SUM(refund_allocation.amount_applied), 0)
                                    INTO reserved_refund_amount
                                    FROM payment_allocation refund_allocation
                                    JOIN payment_transaction refund_transaction
                                      ON refund_transaction.id = refund_allocation.payment_transaction_id
                                    WHERE refund_allocation.original_payment_allocation_id = allocation_row.original_payment_allocation_id
                                      AND refund_transaction.kind IN ('REFUND', 'DEPOSIT_REFUND')
                                      AND refund_transaction.status IN ('PENDING', 'SETTLED', 'REVERSED');
            
                                    IF reserved_refund_amount > refundable_amount THEN
                                        RAISE EXCEPTION 'refund_exceeds_original_tender_capacity'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                ELSE
                                    IF NOT allocation_row.shop_enabled THEN
                                        RAISE EXCEPTION 'payment_method_not_enabled_for_shop'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF allocation_row.original_payment_allocation_id IS NOT NULL
                                       OR allocation_row.cash_paid_out IS NOT NULL
                                       OR allocation_row.card_refunded_amount IS NOT NULL THEN
                                        RAISE EXCEPTION 'invalid_payment_allocation_shape'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF allocation_row.method_code = 'CASH' THEN
                                        IF allocation_row.amount_tendered IS NULL OR allocation_row.change_amount IS NULL THEN
                                            RAISE EXCEPTION 'invalid_cash_payment_allocation_shape'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSIF allocation_row.method_code = 'CARD' THEN
                                        IF allocation_row.amount_tendered IS NOT NULL OR allocation_row.change_amount IS NOT NULL THEN
                                            RAISE EXCEPTION 'invalid_card_payment_allocation_shape'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                        IF payment_row.status = 'SETTLED'
                                           AND NULLIF(btrim(allocation_row.provider_reference), '') IS NULL THEN
                                            RAISE EXCEPTION 'settled_card_payment_requires_provider_reference'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSE
                                        RAISE EXCEPTION 'unsupported_payment_method'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                END IF;
                            END LOOP;
            
                            IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND') THEN
                                IF payment_row.kind = 'DEPOSIT_REFUND' THEN
                                    SELECT available_held INTO deposit_available_held
                                    FROM service_deposit
                                    WHERE id = payment_row.service_deposit_id
                                    FOR UPDATE;
            
                                    SELECT COALESCE(SUM(amount_applied), 0)
                                    INTO pending_deposit_refunds
                                    FROM payment_transaction
                                    WHERE service_deposit_id = payment_row.service_deposit_id
                                      AND kind = 'DEPOSIT_REFUND'
                                      AND status = 'PENDING';
            
                                    IF pending_deposit_refunds > deposit_available_held THEN
                                        RAISE EXCEPTION 'pending_deposit_refunds_exceed_held_balance'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                END IF;
                                RETURN NULL;
                            END IF;
            
                            SELECT
                                COALESCE(SUM(CASE WHEN pm.code = 'CASH' THEN pa.amount_tendered - pa.change_amount ELSE 0 END), 0),
                                COALESCE(SUM(CASE WHEN pm.code = 'CASH' THEN pa.amount_applied ELSE 0 END), 0),
                                COALESCE(BOOL_AND(pm.code = 'CASH'), FALSE)
                            INTO cash_received_total, cash_applied_total, all_allocations_cash
                            FROM payment_allocation pa
                            JOIN payment_method pm ON pm.id = pa.payment_method_id
                            WHERE pa.payment_transaction_id = affected_id;
            
                            IF all_allocations_cash THEN
                                IF cash_received_total <> payment_row.amount_applied + payment_row.cash_rounding_adjustment THEN
                                    RAISE EXCEPTION 'cash_tender_and_rounding_do_not_reconcile'
                                        USING ERRCODE = 'check_violation';
                                END IF;
                            ELSIF payment_row.cash_rounding_adjustment <> 0
                               OR cash_received_total <> cash_applied_total THEN
                                RAISE EXCEPTION 'mixed_tender_cash_amount_does_not_reconcile'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            RETURN NULL;
                        END;
                        $payment$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION validate_payment_transaction_final_state()
                        RETURNS trigger LANGUAGE plpgsql AS $payment$
                        DECLARE
                            affected_id bigint;
                            payment_row payment_transaction%ROWTYPE;
                            original_payment_row payment_transaction%ROWTYPE;
                            allocation_count integer;
                            allocation_total numeric(19,2);
                            allocation_row record;
                            original_allocation record;
                            target_shop_id bigint;
                            target_company_id bigint;
                            target_status text;
                            target_technical_outcome text;
                            shop_is_active boolean;
                            employee_is_active boolean;
                            cash_received_total numeric(19,2);
                            cash_applied_total numeric(19,2);
                            all_allocations_cash boolean;
                            refundable_amount numeric(19,2);
                            reserved_refund_amount numeric(19,2);
                            deposit_available_held numeric(19,2);
                            pending_deposit_refunds numeric(19,2);
                        BEGIN
                            IF TG_TABLE_NAME = 'payment_transaction' THEN
                                IF TG_OP = 'DELETE' THEN affected_id := OLD.id; ELSE affected_id := NEW.id; END IF;
                            ELSE
                                IF TG_OP = 'DELETE' THEN affected_id := OLD.payment_transaction_id; ELSE affected_id := NEW.payment_transaction_id; END IF;
                            END IF;
            
                            SELECT * INTO payment_row
                            FROM payment_transaction
                            WHERE id = affected_id
                            FOR UPDATE;
                            IF NOT FOUND THEN RETURN NULL; END IF;
            
                            IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND') THEN
                                SELECT * INTO original_payment_row
                                FROM payment_transaction
                                WHERE id = payment_row.original_transaction_id
                                FOR UPDATE;
            
                                IF NOT FOUND
                                   OR original_payment_row.company_id <> payment_row.company_id
                                   OR original_payment_row.currency_code <> payment_row.currency_code
                                   OR (payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                       AND original_payment_row.status <> 'SETTLED') THEN
                                    RAISE EXCEPTION 'refund_requires_settled_original_transaction'
                                        USING ERRCODE = 'check_violation';
                                END IF;
            
                                IF payment_row.kind = 'REFUND' THEN
                                    IF original_payment_row.kind <> 'PAYMENT'
                                       OR original_payment_row.sale_id IS DISTINCT FROM payment_row.sale_id
                                       OR original_payment_row.service_order_id IS DISTINCT FROM payment_row.service_order_id
                                       OR payment_row.service_deposit_id IS NOT NULL THEN
                                        RAISE EXCEPTION 'refund_original_target_mismatch'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF payment_row.sale_id IS NOT NULL THEN
                                        SELECT shop_id, company_id, status
                                        INTO target_shop_id, target_company_id, target_status
                                        FROM sale WHERE id = payment_row.sale_id;
                                    ELSE
                                        SELECT shop_id, company_id, status, technical_outcome
                                        INTO target_shop_id, target_company_id, target_status, target_technical_outcome
                                        FROM service_order WHERE id = payment_row.service_order_id;
                                    END IF;
                                ELSE
                                    IF original_payment_row.kind <> 'DEPOSIT_RECEIPT'
                                       OR original_payment_row.service_deposit_id IS DISTINCT FROM payment_row.service_deposit_id
                                       OR payment_row.sale_id IS NOT NULL
                                       OR payment_row.service_order_id IS NOT NULL THEN
                                        RAISE EXCEPTION 'deposit_refund_original_target_mismatch'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    SELECT shop_id, company_id, status
                                    INTO target_shop_id, target_company_id, target_status
                                    FROM service_deposit WHERE id = payment_row.service_deposit_id;
                                END IF;
                            ELSIF payment_row.kind = 'PAYMENT' AND payment_row.sale_id IS NOT NULL THEN
                                SELECT shop_id, company_id, status
                                INTO target_shop_id, target_company_id, target_status
                                FROM sale WHERE id = payment_row.sale_id;
                            ELSIF payment_row.kind = 'PAYMENT' AND payment_row.service_order_id IS NOT NULL THEN
                                SELECT shop_id, company_id, status
                                INTO target_shop_id, target_company_id, target_status
                                FROM service_order WHERE id = payment_row.service_order_id;
                            ELSIF payment_row.kind = 'DEPOSIT_RECEIPT' AND payment_row.service_deposit_id IS NOT NULL THEN
                                SELECT shop_id, company_id, status
                                INTO target_shop_id, target_company_id, target_status
                                FROM service_deposit WHERE id = payment_row.service_deposit_id;
                            ELSE
                                RAISE EXCEPTION 'payment_transaction_target_kind_mismatch'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            IF target_company_id IS DISTINCT FROM payment_row.company_id
                               OR (TG_TABLE_NAME = 'payment_transaction' AND TG_OP = 'INSERT'
                                   AND target_shop_id IS DISTINCT FROM payment_row.shop_id) THEN
                                RAISE EXCEPTION 'payment_transaction_target_scope_mismatch'
                                    USING ERRCODE = 'foreign_key_violation';
                            END IF;
            
                            IF TG_TABLE_NAME = 'payment_transaction' AND TG_OP = 'INSERT' THEN
                                SELECT is_active INTO shop_is_active
                                FROM shop WHERE id = payment_row.shop_id AND company_id = payment_row.company_id;
                                SELECT is_active INTO employee_is_active
                                FROM employee WHERE id = payment_row.employee_id AND company_id = payment_row.company_id;
                                IF NOT COALESCE(shop_is_active, FALSE) OR NOT COALESCE(employee_is_active, FALSE) THEN
                                    RAISE EXCEPTION 'payment_transaction_actor_or_shop_inactive'
                                        USING ERRCODE = 'check_violation';
                                END IF;
                            END IF;
            
                            IF payment_row.kind = 'PAYMENT' AND target_status = 'CANCELLED' THEN
                                RAISE EXCEPTION 'payment_target_is_not_payable'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'DEPOSIT_RECEIPT' AND target_status = 'CLOSED' THEN
                                RAISE EXCEPTION 'deposit_target_is_closed'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'REFUND' AND payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                  AND payment_row.sale_id IS NOT NULL AND target_status = 'CANCELLED' THEN
                                RAISE EXCEPTION 'sale_refund_target_is_cancelled'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'REFUND' AND payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                  AND payment_row.service_order_id IS NOT NULL
                                  AND (target_status NOT IN ('NOT_FIXED', 'PICKED')
                                       OR target_technical_outcome IS DISTINCT FROM 'NOT_FIXED') THEN
                                RAISE EXCEPTION 'service_order_refund_requires_not_fixed_outcome'
                                    USING ERRCODE = 'check_violation';
                            ELSIF payment_row.kind = 'DEPOSIT_REFUND'
                                  AND payment_row.status IN ('PENDING', 'SETTLED', 'REVERSED')
                                  AND target_status = 'CLOSED' THEN
                                RAISE EXCEPTION 'deposit_refund_target_is_closed'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            SELECT COUNT(*), COALESCE(SUM(amount_applied), 0)
                            INTO allocation_count, allocation_total
                            FROM payment_allocation
                            WHERE payment_transaction_id = affected_id;
            
                            IF allocation_count = 0 OR allocation_total <> payment_row.amount_applied THEN
                                RAISE EXCEPTION 'payment_allocation_total_mismatch'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND')
                               AND payment_row.cash_rounding_adjustment <> 0 THEN
                                RAISE EXCEPTION 'refund_cash_rounding_not_supported'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            IF payment_row.cash_rounding_adjustment <> 0 AND EXISTS (
                                SELECT 1
                                FROM payment_allocation pa
                                JOIN payment_method pm ON pm.id = pa.payment_method_id
                                WHERE pa.payment_transaction_id = affected_id AND pm.code <> 'CASH'
                            ) THEN
                                RAISE EXCEPTION 'cash_rounding_requires_cash_only_tender'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            FOR allocation_row IN
                                SELECT pa.*, pm.code AS method_code, pm.is_active,
                                       COALESCE(spm.enabled, FALSE) AS shop_enabled
                                FROM payment_allocation pa
                                JOIN payment_method pm ON pm.id = pa.payment_method_id
                                LEFT JOIN shop_payment_method spm
                                  ON spm.shop_id = payment_row.shop_id
                                 AND spm.payment_method_id = pa.payment_method_id
                                WHERE pa.payment_transaction_id = affected_id
                                ORDER BY pa.id
                            LOOP
                                IF NOT allocation_row.is_active THEN
                                    RAISE EXCEPTION 'payment_method_inactive'
                                        USING ERRCODE = 'check_violation';
                                END IF;
            
                                IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND') THEN
                                    IF allocation_row.original_payment_allocation_id IS NULL
                                       OR allocation_row.amount_tendered IS NOT NULL
                                       OR allocation_row.change_amount IS NOT NULL THEN
                                        RAISE EXCEPTION 'invalid_refund_allocation_shape'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    SELECT original_pa.id,
                                           original_pa.payment_transaction_id,
                                           original_pa.payment_method_id,
                                           original_pa.amount_applied,
                                           original_pa.amount_tendered,
                                           original_pa.change_amount,
                                           original_pm.code AS method_code
                                    INTO original_allocation
                                    FROM payment_allocation original_pa
                                    JOIN payment_method original_pm ON original_pm.id = original_pa.payment_method_id
                                    WHERE original_pa.id = allocation_row.original_payment_allocation_id
                                    FOR UPDATE OF original_pa;
            
                                    IF NOT FOUND THEN
                                        RAISE EXCEPTION 'refund_allocation_must_reference_original_tender'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                    IF original_allocation.payment_transaction_id <> original_payment_row.id
                                       OR original_allocation.payment_method_id <> allocation_row.payment_method_id
                                       OR original_allocation.method_code <> allocation_row.method_code THEN
                                        RAISE EXCEPTION 'refund_allocation_must_reference_original_tender'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF allocation_row.method_code = 'CASH' THEN
                                        IF original_allocation.amount_tendered IS NULL
                                           OR original_allocation.change_amount IS NULL THEN
                                            RAISE EXCEPTION 'original_cash_allocation_is_invalid'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSIF allocation_row.method_code <> 'CARD' THEN
                                        RAISE EXCEPTION 'unsupported_refund_payment_method'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                    refundable_amount := CASE
                                        WHEN allocation_row.method_code = 'CASH'
                                            THEN original_allocation.amount_tendered - original_allocation.change_amount
                                        ELSE original_allocation.amount_applied
                                    END;
            
                                    IF payment_row.status IN ('PENDING', 'FAILED', 'VOIDED') THEN
                                        IF allocation_row.cash_paid_out IS NOT NULL
                                           OR allocation_row.card_refunded_amount IS NOT NULL THEN
                                            RAISE EXCEPTION 'pending_refund_cannot_have_actual_payout'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSIF payment_row.status IN ('SETTLED', 'REVERSED') THEN
                                        IF allocation_row.method_code = 'CASH'
                                           AND (allocation_row.cash_paid_out IS DISTINCT FROM allocation_row.amount_applied
                                                OR allocation_row.card_refunded_amount IS NOT NULL) THEN
                                            RAISE EXCEPTION 'settled_cash_refund_requires_exact_cash_payout'
                                                USING ERRCODE = 'check_violation';
                                        ELSIF allocation_row.method_code = 'CARD'
                                           AND (allocation_row.card_refunded_amount IS DISTINCT FROM allocation_row.amount_applied
                                                OR allocation_row.cash_paid_out IS NOT NULL
                                                OR NULLIF(btrim(allocation_row.provider_reference), '') IS NULL) THEN
                                            RAISE EXCEPTION 'settled_card_refund_requires_exact_card_payout_and_reference'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    END IF;
            
                                    SELECT COALESCE(SUM(refund_allocation.amount_applied), 0)
                                    INTO reserved_refund_amount
                                    FROM payment_allocation refund_allocation
                                    JOIN payment_transaction refund_transaction
                                      ON refund_transaction.id = refund_allocation.payment_transaction_id
                                    WHERE refund_allocation.original_payment_allocation_id = allocation_row.original_payment_allocation_id
                                      AND refund_transaction.kind IN ('REFUND', 'DEPOSIT_REFUND')
                                      AND refund_transaction.status IN ('PENDING', 'SETTLED', 'REVERSED');
            
                                    IF reserved_refund_amount > refundable_amount THEN
                                        RAISE EXCEPTION 'refund_exceeds_original_tender_capacity'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                ELSE
                                    IF NOT allocation_row.shop_enabled THEN
                                        RAISE EXCEPTION 'payment_method_not_enabled_for_shop'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF allocation_row.original_payment_allocation_id IS NOT NULL
                                       OR allocation_row.cash_paid_out IS NOT NULL
                                       OR allocation_row.card_refunded_amount IS NOT NULL THEN
                                        RAISE EXCEPTION 'invalid_payment_allocation_shape'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
            
                                    IF allocation_row.method_code = 'CASH' THEN
                                        IF allocation_row.amount_tendered IS NULL OR allocation_row.change_amount IS NULL THEN
                                            RAISE EXCEPTION 'invalid_cash_payment_allocation_shape'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSIF allocation_row.method_code = 'CARD' THEN
                                        IF allocation_row.amount_tendered IS NOT NULL OR allocation_row.change_amount IS NOT NULL THEN
                                            RAISE EXCEPTION 'invalid_card_payment_allocation_shape'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                        IF payment_row.status = 'SETTLED'
                                           AND NULLIF(btrim(allocation_row.provider_reference), '') IS NULL THEN
                                            RAISE EXCEPTION 'settled_card_payment_requires_provider_reference'
                                                USING ERRCODE = 'check_violation';
                                        END IF;
                                    ELSE
                                        RAISE EXCEPTION 'unsupported_payment_method'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                END IF;
                            END LOOP;
            
                            IF payment_row.kind IN ('REFUND', 'DEPOSIT_REFUND') THEN
                                IF payment_row.kind = 'DEPOSIT_REFUND' THEN
                                    SELECT available_held INTO deposit_available_held
                                    FROM service_deposit
                                    WHERE id = payment_row.service_deposit_id
                                    FOR UPDATE;
            
                                    SELECT COALESCE(SUM(amount_applied), 0)
                                    INTO pending_deposit_refunds
                                    FROM payment_transaction
                                    WHERE service_deposit_id = payment_row.service_deposit_id
                                      AND kind = 'DEPOSIT_REFUND'
                                      AND status = 'PENDING';
            
                                    IF pending_deposit_refunds > deposit_available_held THEN
                                        RAISE EXCEPTION 'pending_deposit_refunds_exceed_held_balance'
                                            USING ERRCODE = 'check_violation';
                                    END IF;
                                END IF;
                                RETURN NULL;
                            END IF;
            
                            SELECT
                                COALESCE(SUM(CASE WHEN pm.code = 'CASH' THEN pa.amount_tendered - pa.change_amount ELSE 0 END), 0),
                                COALESCE(SUM(CASE WHEN pm.code = 'CASH' THEN pa.amount_applied ELSE 0 END), 0),
                                COALESCE(BOOL_AND(pm.code = 'CASH'), FALSE)
                            INTO cash_received_total, cash_applied_total, all_allocations_cash
                            FROM payment_allocation pa
                            JOIN payment_method pm ON pm.id = pa.payment_method_id
                            WHERE pa.payment_transaction_id = affected_id;
            
                            IF all_allocations_cash THEN
                                IF cash_received_total <> payment_row.amount_applied + payment_row.cash_rounding_adjustment THEN
                                    RAISE EXCEPTION 'cash_tender_and_rounding_do_not_reconcile'
                                        USING ERRCODE = 'check_violation';
                                END IF;
                            ELSIF payment_row.cash_rounding_adjustment <> 0
                               OR cash_received_total <> cash_applied_total THEN
                                RAISE EXCEPTION 'mixed_tender_cash_amount_does_not_reconcile'
                                    USING ERRCODE = 'check_violation';
                            END IF;
            
                            RETURN NULL;
                        END;
                        $payment$;
            """);
    }
}
