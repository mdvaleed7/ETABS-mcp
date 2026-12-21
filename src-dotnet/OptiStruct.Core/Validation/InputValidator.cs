namespace OptiStruct.Core.Validation;

public enum ValidationSeverity
{
    Info,
    Warning,
    Error
}

public sealed record ValidationIssue(
    string Code,
    ValidationSeverity Severity,
    string Field,
    string Message);

public sealed class ValidationResult
{
    private readonly List<ValidationIssue> _issues = new();

    public IReadOnlyList<ValidationIssue> Issues => _issues;
    public bool IsValid => !_issues.Any(i => i.Severity == ValidationSeverity.Error);

    public void AddError(string code, string field, string message) =>
        _issues.Add(new ValidationIssue(code, ValidationSeverity.Error, field, message));

    public void AddWarning(string code, string field, string message) =>
        _issues.Add(new ValidationIssue(code, ValidationSeverity.Warning, field, message));

    public void AddInfo(string code, string field, string message) =>
        _issues.Add(new ValidationIssue(code, ValidationSeverity.Info, field, message));

    public void ThrowIfInvalid()
    {
        if (!IsValid)
        {
            string joined = string.Join("; ", _issues.Where(i => i.Severity == ValidationSeverity.Error).Select(i => $"[{i.Code}] {i.Field}: {i.Message}"));
            throw new ArgumentException($"Validation failed: {joined}");
        }
    }
}

public static class InputValidator
{
    public static void RequirePositive(ValidationResult vr, double value, string field, string code = "VAL_POS")
    {
        if (!double.IsFinite(value) || value <= 0.0)
            vr.AddError(code, field, $"{field} must be a finite positive number (got {value}).");
    }

    public static void RequireNonNegative(ValidationResult vr, double value, string field, string code = "VAL_NONNEG")
    {
        if (!double.IsFinite(value) || value < 0.0)
            vr.AddError(code, field, $"{field} must be a finite non-negative number (got {value}).");
    }

    public static void RequireRange(ValidationResult vr, double value, double min, double max, string field, string code = "VAL_RANGE")
    {
        if (!double.IsFinite(value) || value < min || value > max)
            vr.AddError(code, field, $"{field} must be between {min} and {max} (got {value}).");
    }

    public static void RequireNotBlank(ValidationResult vr, string? value, string field, string code = "VAL_REQ")
    {
        if (string.IsNullOrWhiteSpace(value))
            vr.AddError(code, field, $"{field} is required and cannot be blank.");
    }
}
