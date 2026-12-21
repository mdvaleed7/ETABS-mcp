namespace EtabsMcp.Server;

public sealed record InstalledEtabsInfo(int MajorVersion, string ExecutablePath);

public sealed record EtabsStatus(
    bool Connected,
    string ModelFile,
    bool? ModelIsLocked,
    string? EtabsVersion = null,
    int? MajorVersion = null,
    string? ConnectionMode = null,
    string? PresentUnits = null,
    IReadOnlyList<InstalledEtabsInfo>? InstalledVersions = null,
    string? Message = null);

public sealed record StoryDriftRow(
    string Story,
    string LoadCase,
    string StepType,
    double StepNum,
    string Direction,
    double DriftRatio,
    string Label = "",
    double X = 0,
    double Y = 0,
    double Z = 0);

public sealed record StoryDriftTableResult(int ReturnCode, int DeclaredCount, IReadOnlyList<StoryDriftRow> Rows);

/// <summary>
/// Abstraction over CSI ETABS COM API (ETABSv1.dll, verified for ETABS v22, v23, and v24).
/// Implementations MUST NEVER call ApplicationExit during Detach or Dispose.
/// </summary>
public interface IEtabsAdapter : IDisposable
{
    bool IsConnected { get; }
    bool AttachToRunning(out string message);
    bool ConnectOrLaunch(bool attachToExisting, string? preferredVersion, string? programPath, out string message);
    void Detach();
    EtabsStatus GetStatus();
    IReadOnlyList<InstalledEtabsInfo> DiscoverInstalledVersions();

    IReadOnlyList<string> GetStoryNames();
    IReadOnlyList<string> GetFrameNames(string? groupName = null);
    IReadOnlyList<string> GetAreaNames(string? groupName = null);

    /// <summary>FrameObj.SetModifiers: 8 elements [Area, As2, As3, Torsion, I22, I33, Mass, Weight].</summary>
    int SetFrameModifiers(string name, double[] modifiers8);

    /// <summary>AreaObj.SetModifiers: 10 elements [F11, F22, F12, M11, M22, M12, V13, V23, Mass, Weight].</summary>
    int SetAreaModifiers(string name, double[] modifiers10);

    IReadOnlyList<string> GetLoadCaseNames();
    IReadOnlyList<string> GetLoadComboNames();
    (bool Selected, int ReturnCode) GetCaseSelectedForOutput(string name);
    (bool Selected, int ReturnCode) GetComboSelectedForOutput(string name);
    int SetCaseSelectedForOutput(string name, bool selected);
    int SetComboSelectedForOutput(string name, bool selected);

    StoryDriftTableResult GetStoryDrifts();

    /// <summary>
    /// General verified COM invocation helper on SapModel or a dot-separated sub-interface.
    /// Returns the raw COM return value (int status code or scalar) and updates ByRef slots in args in-place.
    /// </summary>
    object? InvokeCom(string interfacePath, string methodName, object?[] args, int[]? byRefIndices = null);

    /// <summary>Checks whether a method exists on a COM sub-interface (for v22/v23/v24 capability detection).</summary>
    bool HasComMethod(string interfacePath, string methodName);

    /// <summary>Guarded escape hatch for public SapModel COM calls (blocks ApplicationExit and private/dunder traversal).</summary>
    object? InvokeRawApi(string interfacePath, string methodName, object?[] arguments);
}
