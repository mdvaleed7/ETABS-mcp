namespace EtabsMcp.Server;

/// <summary>Corroborates the ETABS saved path without treating an arbitrary temporary extension as a model.</summary>
public static class EtabsSavedModelPath
{
    public static bool IsWorkingAlias(string? value) =>
        value?.EndsWith(".$et", StringComparison.OrdinalIgnoreCase) == true;

    public static string Corroborate(string workingAlias, string? savedBasename, string? reportedDirectory)
    {
        if (!IsWorkingAlias(workingAlias) || !Path.IsPathFullyQualified(workingAlias) ||
            string.IsNullOrWhiteSpace(savedBasename) || string.IsNullOrWhiteSpace(reportedDirectory) ||
            !Path.IsPathFullyQualified(reportedDirectory) ||
            !Path.GetFileName(savedBasename).Equals(savedBasename, StringComparison.Ordinal) ||
            !Path.GetExtension(savedBasename).Equals(".edb", StringComparison.OrdinalIgnoreCase))
            return workingAlias;

        string working = Path.GetFullPath(workingAlias);
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(reportedDirectory));
        if (!string.Equals(Path.GetDirectoryName(working), directory, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileNameWithoutExtension(working).Equals(
                Path.GetFileNameWithoutExtension(savedBasename), StringComparison.OrdinalIgnoreCase))
            return workingAlias;

        string saved = Path.Combine(directory, savedBasename);
        return File.Exists(saved) ? saved : workingAlias;
    }
}
