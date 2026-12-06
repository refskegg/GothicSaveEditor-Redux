using System.Text;
using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Lexer;

public sealed class DaedalusLexer
{
    public (IReadOnlyList<DaedalusToken> Tokens, IReadOnlyList<DaedalusParseDiagnostic> Diagnostics) Tokenize(
        string source,
        string filePath = "<memory>")
    {
        var tokens = new List<DaedalusToken>(Math.Max(64, source.Length / 6));
        var diagnostics = new List<DaedalusParseDiagnostic>();

        int i = 0;
        int len = source.Length;
        int line = 1;
        int col = 1;

        while (i < len)
        {
            char c = source[i];

            // Whitespace
            if (char.IsWhiteSpace(c))
            {
                if (c == '\r')
                {
                    if (i + 1 < len && source[i + 1] == '\n') i++;
                    line++;
                    col = 1;
                }
                else if (c == '\n')
                {
                    line++;
                    col = 1;
                }
                else
                {
                    col++;
                }
                i++;
                continue;
            }

            // Line comment //
            if (c == '/' && i + 1 < len && source[i + 1] == '/')
            {
                i += 2;
                while (i < len && source[i] != '\n' && source[i] != '\r')
                    i++;
                continue;
            }

            // Block comment /* ... */
            if (c == '/' && i + 1 < len && source[i + 1] == '*')
            {
                int startLine = line;
                int startCol = col;
                i += 2;
                col += 2;
                bool closed = false;
                while (i < len)
                {
                    if (source[i] == '*' && i + 1 < len && source[i + 1] == '/')
                    {
                        i += 2;
                        col += 2;
                        closed = true;
                        break;
                    }
                    if (source[i] == '\r')
                    {
                        if (i + 1 < len && source[i + 1] == '\n') i++;
                        line++;
                        col = 1;
                    }
                    else if (source[i] == '\n')
                    {
                        line++;
                        col = 1;
                    }
                    else
                    {
                        col++;
                    }
                    i++;
                }

                if (!closed)
                {
                    diagnostics.Add(new DaedalusParseDiagnostic(
                        DaedalusDiagnosticSeverity.Warning,
                        "Unclosed block comment.",
                        new DaedalusSourceLocation(filePath, startLine, startCol)));
                }
                continue;
            }

            // String literal
            if (c == '"')
            {
                int startOffset = i;
                int startLine = line;
                int startCol = col;
                i++;
                col++;
                var sb = new StringBuilder();
                bool closed = false;

                while (i < len)
                {
                    char sc = source[i];
                    if (sc == '\\' && i + 1 < len)
                    {
                        char next = source[i + 1];
                        if (next == '"' || next == '\\')
                        {
                            sb.Append(next);
                            i += 2;
                            col += 2;
                            continue;
                        }
                        if (next == 'n')
                        {
                            sb.Append('\n');
                            i += 2;
                            col += 2;
                            continue;
                        }
                        if (next == 't')
                        {
                            sb.Append('\t');
                            i += 2;
                            col += 2;
                            continue;
                        }
                    }

                    if (sc == '"')
                    {
                        i++;
                        col++;
                        closed = true;
                        break;
                    }

                    if (sc == '\r' || sc == '\n')
                    {
                        if (sc == '\r' && i + 1 < len && source[i + 1] == '\n') i++;
                        sb.Append('\n');
                        line++;
                        col = 1;
                        i++;
                        continue;
                    }

                    sb.Append(sc);
                    i++;
                    col++;
                }

                if (!closed)
                {
                    diagnostics.Add(new DaedalusParseDiagnostic(
                        DaedalusDiagnosticSeverity.Warning,
                        "Unclosed string literal.",
                        new DaedalusSourceLocation(filePath, startLine, startCol)));
                }

                tokens.Add(new DaedalusToken(DaedalusTokenKind.StringLiteral, sb.ToString(), startLine, startCol, startOffset, i));
                continue;
            }

            // Identifier or keyword (supports letters, digits, _, and international letters)
            if (char.IsLetter(c) || c == '_')
            {
                int startOffset = i;
                int startLine = line;
                int startCol = col;
                i++;
                col++;
                while (i < len && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                {
                    i++;
                    col++;
                }
                tokens.Add(new DaedalusToken(DaedalusTokenKind.Identifier, source[startOffset..i], startLine, startCol, startOffset, i));
                continue;
            }

            // Numbers (int or float)
            if (char.IsDigit(c))
            {
                int startOffset = i;
                int startLine = line;
                int startCol = col;
                bool isFloat = false;
                i++;
                col++;
                while (i < len && char.IsDigit(source[i]))
                {
                    i++;
                    col++;
                }
                if (i < len && source[i] == '.' && i + 1 < len && char.IsDigit(source[i + 1]))
                {
                    isFloat = true;
                    i++;
                    col++;
                    while (i < len && char.IsDigit(source[i]))
                    {
                        i++;
                        col++;
                    }
                }
                tokens.Add(new DaedalusToken(
                    isFloat ? DaedalusTokenKind.FloatLiteral : DaedalusTokenKind.IntLiteral,
                    source[startOffset..i],
                    startLine,
                    startCol,
                    startOffset,
                    i));
                continue;
            }

            // Two-character operators
            if (i + 1 < len)
            {
                char n = source[i + 1];
                DaedalusTokenKind? twoChar = (c, n) switch
                {
                    ('=', '=') => DaedalusTokenKind.EqualEqual,
                    ('!', '=') => DaedalusTokenKind.NotEqual,
                    ('<', '=') => DaedalusTokenKind.LessEqual,
                    ('>', '=') => DaedalusTokenKind.GreaterEqual,
                    ('&', '&') => DaedalusTokenKind.AndAnd,
                    ('|', '|') => DaedalusTokenKind.OrOr,
                    ('+', '=') => DaedalusTokenKind.PlusEqual,
                    ('-', '=') => DaedalusTokenKind.MinusEqual,
                    _ => null
                };

                if (twoChar.HasValue)
                {
                    tokens.Add(new DaedalusToken(twoChar.Value, source.Substring(i, 2), line, col, i, i + 2));
                    i += 2;
                    col += 2;
                    continue;
                }
            }

            // Single-character operators & punctuation
            DaedalusTokenKind? oneChar = c switch
            {
                '=' => DaedalusTokenKind.Assign,
                '<' => DaedalusTokenKind.Less,
                '>' => DaedalusTokenKind.Greater,
                '+' => DaedalusTokenKind.Plus,
                '-' => DaedalusTokenKind.Minus,
                '*' => DaedalusTokenKind.Star,
                '/' => DaedalusTokenKind.Slash,
                '!' => DaedalusTokenKind.Bang,
                '&' => DaedalusTokenKind.Ampersand,
                '|' => DaedalusTokenKind.Pipe,
                '(' => DaedalusTokenKind.OpenParen,
                ')' => DaedalusTokenKind.CloseParen,
                '{' => DaedalusTokenKind.OpenBrace,
                '}' => DaedalusTokenKind.CloseBrace,
                '[' => DaedalusTokenKind.OpenBracket,
                ']' => DaedalusTokenKind.CloseBracket,
                ';' => DaedalusTokenKind.Semicolon,
                ',' => DaedalusTokenKind.Comma,
                '.' => DaedalusTokenKind.Dot,
                _ => null
            };

            if (oneChar.HasValue)
            {
                tokens.Add(new DaedalusToken(oneChar.Value, source.Substring(i, 1), line, col, i, i + 1));
            }

            i++;
            col++;
        }

        tokens.Add(new DaedalusToken(DaedalusTokenKind.EndOfFile, string.Empty, line, col, len, len));
        return (tokens, diagnostics);
    }
}
