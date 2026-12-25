-- DATA-05: Seed the Company-scoped A/B/C cosmetic condition grades.

INSERT INTO refurbished_condition_grade (company_id, code, name, is_active)
SELECT company.id, grade.code, grade.name, TRUE
FROM company
CROSS JOIN (
    VALUES
        ('A', 'Excellent'),
        ('B', 'Very Good'),
        ('C', 'Good')
) AS grade(code, name)
ON CONFLICT (company_id, code) DO NOTHING;

CREATE OR REPLACE FUNCTION seed_refurbished_condition_grades()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO refurbished_condition_grade (company_id, code, name, is_active)
    VALUES
        (NEW.id, 'A', 'Excellent', TRUE),
        (NEW.id, 'B', 'Very Good', TRUE),
        (NEW.id, 'C', 'Good', TRUE)
    ON CONFLICT (company_id, code) DO NOTHING;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_company_seed_refurbished_condition_grades ON company;

CREATE TRIGGER trg_company_seed_refurbished_condition_grades
AFTER INSERT ON company
FOR EACH ROW
EXECUTE FUNCTION seed_refurbished_condition_grades();
