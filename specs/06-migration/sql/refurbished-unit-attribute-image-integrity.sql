-- DATA-05: Typed attribute integrity and private image evidence constraints.
-- Apply after ProductAttributeDefinition, RefurbishedUnitAttributeValue,
-- StoredImage and RefurbishedUnitImage tables have been created.

CREATE OR REPLACE FUNCTION validate_refurbished_unit_attribute_value()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    definition_data_type TEXT;
    definition_category_id BIGINT;
    definition_options JSONB;
    unit_category_id BIGINT;
BEGIN
    SELECT data_type, product_category_id, allowed_options_json
    INTO definition_data_type, definition_category_id, definition_options
    FROM product_attribute_definition
    WHERE id = NEW.product_attribute_definition_id
      AND company_id = NEW.company_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Product attribute definition was not found in the unit Company'
            USING ERRCODE = '23503';
    END IF;

    SELECT ci.product_category_id
    INTO unit_category_id
    FROM refurbished_unit ru
    JOIN catalog_item ci
      ON ci.id = ru.product_catalog_item_id
     AND ci.company_id = ru.company_id
    WHERE ru.id = NEW.refurbished_unit_id
      AND ru.company_id = NEW.company_id;

    IF NOT FOUND OR unit_category_id IS DISTINCT FROM definition_category_id THEN
        RAISE EXCEPTION 'Attribute definition category does not match the RefurbishedUnit Product category'
            USING ERRCODE = '23514';
    END IF;

    IF definition_data_type = 'TEXT' AND NEW.text_value IS NOT NULL THEN
        RETURN NEW;
    ELSIF definition_data_type = 'NUMBER' AND NEW.number_value IS NOT NULL THEN
        RETURN NEW;
    ELSIF definition_data_type = 'BOOLEAN' AND NEW.boolean_value IS NOT NULL THEN
        RETURN NEW;
    ELSIF definition_data_type = 'DATE' AND NEW.date_value IS NOT NULL THEN
        RETURN NEW;
    ELSIF definition_data_type = 'OPTION' AND NEW.option_value IS NOT NULL THEN
        IF NOT EXISTS (
            SELECT 1
            FROM jsonb_array_elements_text(definition_options) AS option_value(value)
            WHERE option_value.value = NEW.option_value
        ) THEN
            RAISE EXCEPTION 'Option value is not allowed by the ProductAttributeDefinition'
                USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'Typed attribute value does not match ProductAttributeDefinition data type %', definition_data_type
        USING ERRCODE = '23514';
END;
$$;

DROP TRIGGER IF EXISTS trg_validate_refurbished_unit_attribute_value ON refurbished_unit_attribute_value;

CREATE TRIGGER trg_validate_refurbished_unit_attribute_value
BEFORE INSERT OR UPDATE OF refurbished_unit_id, company_id, product_attribute_definition_id,
    text_value, number_value, boolean_value, date_value, option_value
ON refurbished_unit_attribute_value
FOR EACH ROW
EXECUTE FUNCTION validate_refurbished_unit_attribute_value();

CREATE OR REPLACE FUNCTION enforce_refurbished_unit_image_limit()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    locked_unit_id BIGINT;
    image_count INTEGER;
BEGIN
    SELECT id
    INTO locked_unit_id
    FROM refurbished_unit
    WHERE id = NEW.refurbished_unit_id
      AND company_id = NEW.company_id
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'RefurbishedUnit was not found in the image Company'
            USING ERRCODE = '23503';
    END IF;

    SELECT count(*)
    INTO image_count
    FROM refurbished_unit_image
    WHERE refurbished_unit_id = NEW.refurbished_unit_id
      AND company_id = NEW.company_id;

    IF image_count >= 10 THEN
        RAISE EXCEPTION 'A RefurbishedUnit may have at most 10 images'
            USING ERRCODE = '23514';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_refurbished_unit_image_limit ON refurbished_unit_image;

CREATE TRIGGER trg_refurbished_unit_image_limit
BEFORE INSERT ON refurbished_unit_image
FOR EACH ROW
EXECUTE FUNCTION enforce_refurbished_unit_image_limit();

CREATE OR REPLACE FUNCTION reject_refurbished_image_evidence_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'Stored image evidence is immutable'
        USING ERRCODE = '23514';
END;
$$;

DROP TRIGGER IF EXISTS trg_stored_image_immutable ON stored_image;

CREATE TRIGGER trg_stored_image_immutable
BEFORE UPDATE OR DELETE ON stored_image
FOR EACH ROW
EXECUTE FUNCTION reject_refurbished_image_evidence_mutation();

DROP TRIGGER IF EXISTS trg_refurbished_unit_image_immutable ON refurbished_unit_image;

CREATE TRIGGER trg_refurbished_unit_image_immutable
BEFORE UPDATE OR DELETE ON refurbished_unit_image
FOR EACH ROW
EXECUTE FUNCTION reject_refurbished_image_evidence_mutation();
