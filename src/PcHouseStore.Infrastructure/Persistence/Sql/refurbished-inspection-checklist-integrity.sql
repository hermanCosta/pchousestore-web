-- DATA-05: Category-specific inspection checklist definitions.
-- items_json contract:
-- [{ "item_id": "startup", "name": "Startup", "required": true, "display_order": 10 }]
-- Definitions are versioned. Only one active checklist may exist per Company/category.
-- Inspection records copy the definition and required flags into immutable JSON snapshots.

CREATE OR REPLACE FUNCTION validate_refurbished_inspection_checklist_items()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF jsonb_typeof(NEW.items_json) <> 'array' OR jsonb_array_length(NEW.items_json) = 0 THEN
        RAISE EXCEPTION 'Inspection checklist must contain at least one item'
            USING ERRCODE = '23514';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.items_json) AS item(value)
        WHERE length(btrim(COALESCE(item.value ->> 'item_id', ''))) = 0
           OR length(btrim(COALESCE(item.value ->> 'name', ''))) = 0
           OR COALESCE(item.value ->> 'required', '') NOT IN ('true', 'false')
           OR COALESCE(item.value ->> 'display_order', '') !~ '^[0-9]+$'
    ) THEN
        RAISE EXCEPTION 'Inspection checklist item definition is invalid'
            USING ERRCODE = '23514';
    END IF;

    IF EXISTS (
        SELECT 1
        FROM jsonb_array_elements(NEW.items_json) AS item(value)
        GROUP BY item.value ->> 'item_id'
        HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'Inspection checklist item identifiers must be unique'
            USING ERRCODE = '23514';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_validate_refurbished_inspection_checklist_items ON refurbished_inspection_checklist;

CREATE TRIGGER trg_validate_refurbished_inspection_checklist_items
BEFORE INSERT OR UPDATE OF items_json ON refurbished_inspection_checklist
FOR EACH ROW
EXECUTE FUNCTION validate_refurbished_inspection_checklist_items();
