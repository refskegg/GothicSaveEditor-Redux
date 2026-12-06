using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Search;

public sealed record DaedalusSearchHit(
    string NodeId,
    DaedalusNodeKind Kind,
    string PrimaryText,
    string SecondaryText,
    string MatchedField,
    int Score);
