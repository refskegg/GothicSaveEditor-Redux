using GSE.Daedalus.Lexer;

namespace GSE.Tests.Daedalus;

public class DaedalusLexerTests
{
    [Fact]
    public void Tokenize_HandlesCommentsStringsOperators_AndLineColumns()
    {
        string src = "// line comment\n" +
                     "const string TOPIC_Test = \"Żółć \\\"Привет\\\" ÄÖÜ\";\n" +
                     "/* block \n comment */\n" +
                     "if (MIS_Test == 1 && !DIA_Done) { MIS_Test += 2; }";

        var lexer = new DaedalusLexer();
        var (tokens, diags) = lexer.Tokenize(src, "test.d");

        Assert.Empty(diags);
        Assert.Contains(tokens, t => t.Kind == DaedalusTokenKind.StringLiteral && t.Text == "Żółć \"Привет\" ÄÖÜ");
        Assert.Contains(tokens, t => t.Kind == DaedalusTokenKind.EqualEqual);
        Assert.Contains(tokens, t => t.Kind == DaedalusTokenKind.AndAnd);
        Assert.Contains(tokens, t => t.Kind == DaedalusTokenKind.PlusEqual);

        var ifTok = tokens.First(t => t.Text == "if");
        Assert.Equal(5, ifTok.Line);
        Assert.Equal(1, ifTok.Column);
    }

    [Fact]
    public void Tokenize_ReportsDiagnostic_OnUnclosedBlockComment()
    {
        var lexer = new DaedalusLexer();
        var (_, diags) = lexer.Tokenize("/* unclosed", "broken.d");
        Assert.Single(diags);
    }
}
