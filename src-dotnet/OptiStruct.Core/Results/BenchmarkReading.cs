namespace OptiStruct.Core.Results;

// A match says only that a measured scalar agrees with a reference for this exact case.
public sealed record BenchmarkReading(string Case, string Unit, double? Value, bool Current)
{
    public string Compare(string expectedCase, string expectedUnit, double reference, double absoluteTolerance)
    {
        if(!double.IsFinite(reference) || !double.IsFinite(absoluteTolerance) || absoluteTolerance<0 ||
           string.IsNullOrWhiteSpace(expectedCase) || string.IsNullOrWhiteSpace(expectedUnit))
            throw new ArgumentException("Require a named case, units, finite reference and nonnegative tolerance.");
        if(!Current || Case!=expectedCase || Unit!=expectedUnit || Value is not double x || !double.IsFinite(x))
            return "NOT_CHECKED";
        return Math.Abs(x-reference)<=absoluteTolerance ? "MATCH" : "MISMATCH";
    }
}
