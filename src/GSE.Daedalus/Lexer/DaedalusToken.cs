namespace GSE.Daedalus.Lexer;

public readonly record struct DaedalusToken(
    DaedalusTokenKind Kind,
    string Text,
    int Line,
    int Column,
    int StartOffset,
    int EndOffset);
