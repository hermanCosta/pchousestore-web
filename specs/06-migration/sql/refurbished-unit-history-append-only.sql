-- DATA-05: REF-owned audit and inspection evidence is append-only.

CREATE OR REPLACE FUNCTION reject_refurbished_unit_history_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'RefurbishedUnit audit and inspection evidence is append-only'
        USING ERRCODE = '23514';
END;
$$;

DROP TRIGGER IF EXISTS trg_refurbished_unit_event_immutable ON refurbished_unit_event;

CREATE TRIGGER trg_refurbished_unit_event_immutable
BEFORE UPDATE OR DELETE ON refurbished_unit_event
FOR EACH ROW
EXECUTE FUNCTION reject_refurbished_unit_history_mutation();

DROP TRIGGER IF EXISTS trg_refurbished_unit_acquisition_cost_history_immutable ON refurbished_unit_acquisition_cost_history;

CREATE TRIGGER trg_refurbished_unit_acquisition_cost_history_immutable
BEFORE UPDATE OR DELETE ON refurbished_unit_acquisition_cost_history
FOR EACH ROW
EXECUTE FUNCTION reject_refurbished_unit_history_mutation();

DROP TRIGGER IF EXISTS trg_refurbished_unit_sale_price_history_immutable ON refurbished_unit_sale_price_history;

CREATE TRIGGER trg_refurbished_unit_sale_price_history_immutable
BEFORE UPDATE OR DELETE ON refurbished_unit_sale_price_history
FOR EACH ROW
EXECUTE FUNCTION reject_refurbished_unit_history_mutation();

DROP TRIGGER IF EXISTS trg_refurbished_unit_inspection_immutable ON refurbished_unit_inspection;

CREATE TRIGGER trg_refurbished_unit_inspection_immutable
BEFORE UPDATE OR DELETE ON refurbished_unit_inspection
FOR EACH ROW
EXECUTE FUNCTION reject_refurbished_unit_history_mutation();
