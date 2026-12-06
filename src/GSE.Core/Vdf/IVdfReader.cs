namespace GSE.Core.Vdf;

public interface IVdfReader
{
    VdfHeader ReadHeader(string vdfPath);
    IReadOnlyList<VdfEntry> ListEntries(string vdfPath, CancellationToken ct = default);
    byte[] ExtractEntry(string vdfPath, VdfEntry entry);
}
