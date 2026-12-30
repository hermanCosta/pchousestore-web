using PcHouseStore.Application.Refurbished.Inspections;
using PcHouseStore.Application.Security;

namespace PcHouseStore.UnitTests;

public sealed class RefurbishedUnitInspectionValidatorTests
{
    private readonly RefurbishedUnitInspectionValidator _validator = new();

    [Fact]
    public void Validate_AcceptsCompleteResultsWithSupportedStatuses()
    {
        var command = ValidCommand(
            new RefurbishedInspectionItemResult("power", "PASS"),
            new RefurbishedInspectionItemResult("display", "FAIL", "Dead pixels"),
            new RefurbishedInspectionItemResult("battery", "NOT_TESTED"));

        var errors = _validator.Validate(command);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("pass")]
    [InlineData("FAIL ")]
    [InlineData("NOT_TESTED")]
    public void Validate_AcceptsCaseAndWhitespaceForSupportedStatuses(string result)
    {
        var command = ValidCommand(new RefurbishedInspectionItemResult("power", result));

        var errors = _validator.Validate(command);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("PENDING")]
    [InlineData("")]
    public void Validate_RejectsUnsupportedResultStatuses(string result)
    {
        var errors = _validator.Validate(ValidCommand(new RefurbishedInspectionItemResult("power", result)));

        Assert.Contains(errors, error => error.Field == "Results" && error.Code == "invalid_result");
    }

    [Fact]
    public void Validate_RejectsDuplicateItemIdentifiers()
    {
        var errors = _validator.Validate(ValidCommand(
            new RefurbishedInspectionItemResult("power", "PASS"),
            new RefurbishedInspectionItemResult("power", "FAIL")));

        Assert.Contains(errors, error => error.Code == "duplicate_item");
    }

    [Fact]
    public void Validate_RejectsMissingOrBlankItemIdentifiers()
    {
        var errors = _validator.Validate(ValidCommand(new RefurbishedInspectionItemResult(" ", "PASS")));

        Assert.Contains(errors, error => error.Code == "invalid_item_id");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Validate_RejectsResultCountsOutsideOneToOneHundred(int count)
    {
        var results = Enumerable.Range(0, count)
            .Select(index => new RefurbishedInspectionItemResult($"item-{index}", "PASS"))
            .ToArray();

        var errors = _validator.Validate(ValidCommand(results));

        Assert.Contains(errors, error => error.Code == "invalid_count");
    }

    [Fact]
    public void Validate_RejectsOverlongItemNotes()
    {
        var errors = _validator.Validate(ValidCommand(
            new RefurbishedInspectionItemResult("power", "PASS", new string('x', 2001))));

        Assert.Contains(errors, error => error.Code == "notes_too_long");
    }

    [Fact]
    public void Validate_RejectsOverlongInspectionNotesAndCosmeticDefects()
    {
        var command = ValidCommand(new RefurbishedInspectionItemResult("power", "PASS")) with
        {
            Notes = new string('n', 5001),
            KnownCosmeticDefects = new string('d', 5001)
        };

        var errors = _validator.Validate(command);

        Assert.Contains(errors, error => error.Field == "Notes" && error.Code == "too_long");
        Assert.Contains(errors, error => error.Field == "KnownCosmeticDefects" && error.Code == "too_long");
    }

    [Fact]
    public void Validate_RejectsMissingEmployeeCredentials()
    {
        var errors = _validator.Validate(ValidCommand(new RefurbishedInspectionItemResult("power", "PASS")) with
        {
            EmployeeCredentials = null
        });

        Assert.Contains(errors, error => error.Field == "EmployeeCredentials" && error.Code == "required");
    }

    [Fact]
    public void Validate_RejectsInvalidIdentifiers()
    {
        var errors = _validator.Validate(ValidCommand(new RefurbishedInspectionItemResult("power", "PASS")) with
        {
            RefurbishedUnitId = 0,
            ConditionGradeId = -1
        });

        Assert.Contains(errors, error => error.Field == "RefurbishedUnitId");
        Assert.Contains(errors, error => error.Field == "ConditionGradeId");
    }

    private static SubmitRefurbishedUnitInspectionCommand ValidCommand(
        params RefurbishedInspectionItemResult[] results) =>
        new(
            41,
            2,
            null,
            null,
            results,
            new EmployeeCredentialChallenge("EMP001", "employee-secret"));
}
