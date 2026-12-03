using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AudioLab.Conventions.Tests;

/// <summary>Holds the interop to one shared proxy of the page's root element, which no consumer keeps or disposes.</summary>
/// <remarks>The runtime hands out one JSObject per JS object, so a drag that disposed its root element disposed the shortcut listener's too.</remarks>
public sealed class RootElementTests
{
    private const string InteropFolder = "src/AudioLab.Web/Interop/";

    private const string Owner = InteropFolder + "DocumentElement.cs";

    private static readonly string[] _rootSelectors = ["html", ":root"];

    /// <summary>Only DocumentElement queries the root element, so no other interop class holds a proxy of it of its own.</summary>
    [Fact]
    public void OnlyDocumentElementQueriesTheRootElement()
    {
        List<string> offenders = [];
        foreach (string file in InteropFiles())
        {
            string relative = RepoFiles.Relative(file);
            SyntaxNode root = Parse(file);
            bool queries = root.DescendantTokens().Any(token =>
                (token.IsKind(SyntaxKind.StringLiteralToken) && _rootSelectors.Contains(token.ValueText))
                || (token.IsKind(SyntaxKind.IdentifierToken) && token.Text == "documentElement"));
            if (relative != Owner && queries)
            {
                offenders.Add(relative);
            }
        }
        Assert.True(offenders.Count == 0, $"Interop that queries the root element itself (use DocumentElement.Current()): {string.Join(", ", offenders)}");
    }

    /// <summary>No interop class keeps the shared root element in a field or disposes it with using, so a drag cannot dispose it for the shortcut listener.</summary>
    [Fact]
    public void NoInteropKeepsOrDisposesTheSharedRootElement()
    {
        List<string> offenders = [];
        foreach (string file in InteropFiles())
        {
            string relative = RepoFiles.Relative(file);
            SyntaxNode root = Parse(file);
            bool misuses = root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(IsCurrent).Any(KeptOrDisposed);
            if (relative != Owner && misuses)
            {
                offenders.Add(relative);
            }
        }
        Assert.True(offenders.Count == 0, $"Interop that keeps or disposes DocumentElement.Current() (call it at each use instead): {string.Join(", ", offenders)}");
    }

    private static bool IsCurrent(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "DocumentElement" }, Name.Identifier.Text: "Current" };

    // The element itself is the value held: a using declaration or statement disposes it, a field or an assignment to one keeps it.
    private static bool KeptOrDisposed(InvocationExpressionSyntax call) => call.Parent switch
    {
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } =>
            declaration.Parent is FieldDeclarationSyntax or UsingStatementSyntax
            || (declaration.Parent is LocalDeclarationStatementSyntax local && !local.UsingKeyword.IsKind(SyntaxKind.None)),
        AssignmentExpressionSyntax assignment => assignment.Right == call && assignment.Left.ToString().StartsWith('_'),
        UsingStatementSyntax => true,
        _ => false,
    };

    private static IEnumerable<string> InteropFiles() =>
        RepoFiles.WithExtensions(".cs").Where(file => RepoFiles.Relative(file).StartsWith(InteropFolder, StringComparison.Ordinal));

    private static SyntaxNode Parse(string file) => CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
}
