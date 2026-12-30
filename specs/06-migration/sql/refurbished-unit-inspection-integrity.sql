-- DATA-05: Inspection snapshots and post-registration saleability.
-- JSON snapshot contract:
-- required_item_configuration_snapshot_json: [{ "item_id": "...", "required": true }]
-- checklist_results_json: [{ "item_id": "...", "result": "PASS|FAIL|NOT_TESTED", "notes": "..." }]
-- Initial RefurbishedUnit registration remains AVAILABLE without an inspection row.

CREATE OR REPLACE FUNCTION validate_refurbished_unit_inspection_snapshot()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    unit_status TEXT;
    unit_shop_id BIGINT;
    has_mandatory_failure BOOLEAN;
    has_mandatory_incomplete BOOLEAN;
    expected_functional_status TEXT;
BEGIN
    IF EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
        WHERE length(btrim(COALESCE(result_item.value ->> 'item_id', ''))) = 0
           OR COALESCE(result_item.value ->> 'result', '') NOT IN ('PASS', 'FAIL', 'NOT_TESTED')
    ) THEN
        RAISE EXCEPTION 'Inspection checklist results contain an invalid item or result'
            USING ERRCODE = '23514';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
        WHERE length(btrim(COALESCE(required_item.value ->> 'item_id', ''))) = 0
           OR COALESCE(required_item.value ->> 'required', '') NOT IN ('true', 'false')
    ) THEN
        RAISE EXCEPTION 'Inspection required-item snapshot is invalid'
            USING ERRCODE = '23514';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
        GROUP BY result_item.value ->> 'item_id'
        HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'Inspection checklist contains duplicate item identifiers'
            USING ERRCODE = '23514';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
        LEFT JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
        WHERE result_item.value IS NULL
           OR result_item.value ->> 'name' IS DISTINCT FROM required_item.value ->> 'name'
           OR result_item.value ->> 'required' IS DISTINCT FROM required_item.value ->> 'required'
           OR result_item.value ->> 'display_order' IS DISTINCT FROM required_item.value ->> 'display_order'
    ) OR EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
        LEFT JOIN jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
          ON required_item.value ->> 'item_id' = result_item.value ->> 'item_id'
        WHERE required_item.value IS NULL
    ) THEN
        RAISE EXCEPTION 'Inspection results must exactly match the immutable checklist item snapshot'
            USING ERRCODE = '23514';
    END IF;

    SELECT status, current_shop_id
    INTO unit_status, unit_shop_id
    FROM refurbished_unit
    WHERE id = NEW.refurbished_unit_id
      AND company_id = NEW.company_id
    FOR UPDATE;

    IF NOT FOUND OR unit_status NOT IN ('AVAILABLE', 'QUARANTINED') OR unit_shop_id IS DISTINCT FROM NEW.shop_id THEN
        RAISE EXCEPTION 'Inspection must match the current Shop of an AVAILABLE or QUARANTINED RefurbishedUnit'
            USING ERRCODE = '23514';
    END IF;

    SELECT EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
        JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
        WHERE required_item.value ->> 'required' = 'true'
          AND result_item.value ->> 'result' = 'FAIL'
    )
    INTO has_mandatory_failure;

    SELECT EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.required_item_configuration_snapshot_json) AS required_item(value)
        JOIN jsonb_array_elements(NEW.checklist_results_json) AS result_item(value)
          ON result_item.value ->> 'item_id' = required_item.value ->> 'item_id'
        WHERE required_item.value ->> 'required' = 'true'
          AND result_item.value ->> 'result' = 'NOT_TESTED'
    )
    INTO has_mandatory_incomplete;

    expected_functional_status := CASE
        WHEN has_mandatory_failure THEN 'FAILED'
        WHEN has_mandatory_incomplete THEN 'NOT_TESTED'
        ELSE 'PASSED'
    END;

    IF NEW.functional_test_status <> expected_functional_status THEN
        RAISE EXCEPTION 'Inspection functional status does not match its mandatory checklist results'
            USING ERRCODE = '23514';
    END IF;

    IF expected_functional_status <> 'PASSED' THEN
        UPDATE refurbished_unit
        SET status = 'QUARANTINED',
            updated_at = NEW.inspected_at,
            version = version + 1
        WHERE id = NEW.refurbished_unit_id
          AND company_id = NEW.company_id
          AND status = 'AVAILABLE';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_validate_refurbished_unit_inspection_snapshot ON refurbished_unit_inspection;

CREATE TRIGGER trg_validate_refurbished_unit_inspection_snapshot
BEFORE INSERT ON refurbished_unit_inspection
FOR EACH ROW
EXECUTE FUNCTION validate_refurbished_unit_inspection_snapshot();
