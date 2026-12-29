using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Celeste.Mod.StratJournal.Tests;

/// The project's rules that the compiler doesn't check, read from the source itself. A failure says
/// what to do instead.
public class RepoRulesTests
{
    static readonly string Root = Path.GetFullPath(Path.Combine(Here(), "..", ".."));
    static string Here([CallerFilePath] string file = "") => file;

    static readonly (string Name, SyntaxNode Tree)[] Mod = Directory.EnumerateFiles(Path.Combine(Root, "Source"), "*.cs")
        .Concat(Directory.EnumerateFiles(Path.Combine(Root, "Source", "Core"), "*.cs"))
        .Select(p => (Path.GetFileName(p), CSharpSyntaxTree.ParseText(File.ReadAllText(p)).GetRoot())).ToArray();

    static string Read(string file) => File.ReadAllText(Path.Combine(Root, file));

    static IEnumerable<string> Find<T>(Func<T, bool> breaks, params string[] allowed) where T : SyntaxNode =>
        from file in Mod
        where !allowed.Contains(file.Name)
        from node in file.Tree.DescendantNodes().OfType<T>()
        where breaks(node)
        select $"{file.Name}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {node.ToString().Split('\n')[0].Trim()}";

    static void None(IEnumerable<string> found, string instead)
    {
        var list = found.Distinct().ToList();
        Assert.True(list.Count == 0, $"{instead}\n  {string.Join("\n  ", list)}");
    }

    // code

    [Fact]
    public void OnlyTasBridgeUsesCelesteTas() => None(
        Find<IdentifierNameSyntax>(n => n.Identifier.Text is "TAS" or "StudioCommunication", "TasBridge.cs"),
        "CelesteTAS's classes change between versions. Add a member to TasBridge (its CelesteTas class is checked at load) and use that:");

    [Fact]
    public void OnlyViewingSteersCelesteTas() => None(
        Find<InvocationExpressionSyntax>(i => i.Expression.ToString() is "TasBridge.Pause" or "TasBridge.Resume" or "TasBridge.Advance", "Viewing.cs"),
        "Two parts steering CelesteTAS undo each other's work. Tell the Viewing what's wanted, and let it decide:");

    [Fact]
    public void OnlyRealInputReadsDevices()
    {
        var bindings = Settings().Where(p => p.Type.ToString() == "ButtonBinding").Select(p => p.Identifier.Text).ToHashSet();
        None(Find<MemberAccessExpressionSyntax>(m => m.Name.Identifier.Text switch
            {
                "GetState" => m.Expression.ToString() is "Keyboard" or "Mouse" or "GamePad",
                "Mouse" or "Keyboard" or "GamePads" => m.Expression.ToString() == "MInput",
                "Pressed" or "Check" or "Repeating" or "Released" => m.Expression is MemberAccessExpressionSyntax of
                    && (of.Expression.ToString() == "Input" || bindings.Contains(of.Name.Identifier.Text)),
                _ => false,
            }, "RealInput.cs", "StratBook.Input.cs"),
            "While a TAS plays, the game's input is the TAS's and mods' bindings are empty. Use RealInput (only StratBook, on the main menu, uses the game's):");
    }

    [Fact]
    public void OnlyStratFetchGoesOnline() => None(
        Find<IdentifierNameSyntax>(n => n.Identifier.Text is "HttpClient" or "WebClient" or "WebRequest" or "TcpClient" or "Socket", "StratFetch.cs"),
        "The README says when the mod goes online. Only StratFetch may:");

    [Fact]
    public void HooksAreStaticAndRemoved()
    {
        static bool Hook(AssignmentExpressionSyntax a) => Regex.IsMatch(a.Left.ToString(), @"^(On|IL|Everest\.Events|TextInput)\.");
        None(Find<AssignmentExpressionSyntax>(a => a.IsKind(SyntaxKind.AddAssignmentExpression) && Hook(a)
                && (a.Right is LambdaExpressionSyntax || !a.SyntaxTree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(r =>
                    r.IsKind(SyntaxKind.SubtractAssignmentExpression) && r.Left.ToString() == a.Left.ToString() && r.Right.ToString() == a.Right.ToString()))),
            "A hot reload keeps calling a hook that isn't removed. Hook a named method and take it off with -= in the same file's Unload:");
        var hooked = Mod.Select(f => f.Tree.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => a.IsKind(SyntaxKind.AddAssignmentExpression) && Hook(a) && !a.Left.ToString().StartsWith("TextInput"))
            .Select(a => a.Right.ToString().Split('.').Last()).ToHashSet()).SelectMany(s => s).ToHashSet();
        None(Find<MethodDeclarationSyntax>(m => hooked.Contains(m.Identifier.Text) && !m.Modifiers.Any(SyntaxKind.StaticKeyword)),
            "Hooks are static methods:");
    }

    [Fact]
    public void LogsUnderTheModsTag() => None(
        Find<InvocationExpressionSyntax>(i => i.Expression.ToString().StartsWith("Logger.")
            && i.ArgumentList.Arguments.FirstOrDefault()?.ToString() is not ("Tag" or "StratJournalManager.Tag")),
        "Log with StratJournalManager.Tag:");

    [Fact]
    public void WritesFilesThroughATemporaryOne() => None(
        Find<InvocationExpressionSyntax>(i => i.Expression.ToString().StartsWith("File.Write"), "SafeFile.cs"),
        "A crash mid-write leaves half a file. Use SafeFile.Write:");

    static readonly string[] Allocates = { "ToString", "Clean", "Get", "ToList", "ToArray", "Select", "Where", "OrderBy", "Concat", "Format", "Join" };

    [Fact]
    public void DrawsWithoutAllocatingOrReadingFiles()
    {
        static IEnumerable<SyntaxNode> EveryFrame(SyntaxNode file) =>
            from type in file.DescendantNodes().OfType<TypeDeclarationSyntax>()
            where type.BaseList?.Types.Any(t => t.ToString() == "Entity") == true
            from method in type.Members.OfType<MethodDeclarationSyntax>()
            where method.Identifier.Text is "Render" or "Update"
            from node in method.DescendantNodes()
            select node;
        None(from file in Mod
             from node in EveryFrame(file.Tree)
             where node is InterpolatedStringExpressionSyntax or QueryExpressionSyntax
                 || node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call }
                     && (call.Expression.ToString() is "File" or "Directory" || Allocates.Contains(call.Name.Identifier.Text) && call.Expression.ToString() != "Calc")
                 || node is BinaryExpressionSyntax add && add.IsKind(SyntaxKind.AddExpression)
                     && (add.Left is LiteralExpressionSyntax { Token.Value: string } || add.Right is LiteralExpressionSyntax { Token.Value: string })
             select $"{file.Name}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {node.ToString().Split('\n')[0]}",
            "Render and Update run every frame, many times over in a fast-forward. Keep the text and make it again only when what it shows changes (CachedText, PlaybackBar's Labels):");
    }

    [Fact]
    public void AsksTheTimelineWithoutAllocating()
    {
        var scan = TasScan.Read("strat.tas", string.Join("\n", "# @Section, Start", "# @Text, a, for=50", "# @Zone, 1, 2, 3, 4, here", "   100,R", "# @Pause, 1", "   5,J"));
        var timeline = AnnotationTimeline.Build(scan.Parse);
        var active = new List<Annotation>(16);
        void Frames()
        {
            for (int frame = 0; frame < 105; frame++)
            {
                active.Clear();
                timeline.ActiveAt(frame, active);
                timeline.SectionAt(frame);
                timeline.PauseAt(frame);
            }
        }
        Frames();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frames();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void CommentsAreOneLine() => None(
        from file in Mod
        let comments = file.Tree.DescendantTrivia(descendIntoTrivia: false)
            .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia) || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            .Select(t => (Line: t.GetLocation().GetLineSpan().StartLinePosition.Line, Trivia: t)).ToList()
        from comment in comments
        where !comment.Trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || comments.Any(c => c.Line == comment.Line - 1)
        select $"{file.Name}:{comment.Line + 1}: {comment.Trivia.ToString().Split('\n')[0].Trim()}",
        "A comment is one line, for a trap in the game or another mod that no test catches. Say the rest with a name, a test, docs/strat-journal.md or docs/adr:");

    // settings and text

    static IEnumerable<PropertyDeclarationSyntax> Settings() =>
        Mod.Single(f => f.Name == "StratJournalSettings.cs").Tree.DescendantNodes().OfType<PropertyDeclarationSyntax>();

    [Fact]
    public void EveryControlStartsWithAKey()
    {
        var copied = Mod.Single(f => f.Name == "StratJournalSettings.cs").Tree.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text is "PlaybackBindings" or "CopyMissingPlaybackBindings").SelectMany(m => m.DescendantNodes().OfType<IdentifierNameSyntax>()).Select(n => n.Identifier.Text).ToHashSet();
        None(Settings().Where(p => p.Type.ToString() == "ButtonBinding" && !p.AttributeLists.ToString().Contains("DefaultButtonBinding"))
                .Select(p => p.Identifier.Text).Where(n => !copied.Contains(n)),
            "The control starts with no key. Give it a [DefaultButtonBinding], or a copy of the game's binding in PlaybackBindings:");
    }

    static Dictionary<string, string> English() => Read("Dialog/English.txt").Split('\n').Select(l => l.Trim())
        .Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('=', 2)).ToDictionary(l => l[0], l => l[1].Trim());

    [Fact]
    public void DialogIdsAndEnglishMatch()
    {
        var ids = Mod.Single(f => f.Name == "DialogIds.cs").Tree.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .ToDictionary(v => v.Identifier.Text, v => ((LiteralExpressionSyntax)v.Initializer!.Value).Token.ValueText);
        var english = English();
        None(ids.Values.Except(english.Keys), "Add the text to Dialog/English.txt:");
        None(english.Keys.Except(ids.Values), "Nothing shows this text; remove it, or add it to DialogIds:");
        None(ids.Values.Where(id => !id.StartsWith("SJ_")), "Dialog ids are shared by all mods; start them with SJ_:");
        var used = Mod.Where(f => f.Name != "DialogIds.cs").SelectMany(f => f.Tree.DescendantNodes().OfType<IdentifierNameSyntax>()).Select(n => n.Identifier.Text).ToHashSet();
        None(ids.Keys.Where(k => !used.Contains(k)), "Nothing uses this dialog id; remove it and its text:");
    }

    // what players read uses one name for each thing
    static readonly (string Not, string Use)[] Words =
    {
        (@"\bbook\b", "the journal"), (@"\bin-level page\b", "the quick menu"), (@"\bplayback copy\b", "the playback file"),
        (@"#@\s*[A-Z]|# @\s+[A-Z]", "# @Kind"),
    };

    [Fact]
    public void PlayersReadOneNameForEachThing()
    {
        var texts = English().Select(e => ($"English.txt {e.Key}", e.Value)).Append(("README.md", Read("README.md")))
            .Concat(from file in Mod
                    from token in file.Tree.DescendantTokens()
                    where token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.InterpolatedStringTextToken)
                    select ($"{file.Name}:{token.GetLocation().GetLineSpan().StartLinePosition.Line + 1}", token.ValueText));
        None(from text in texts from word in Words
             from Match match in Regex.Matches(text.Item2, word.Not, word.Not[0] == '#' ? RegexOptions.None : RegexOptions.IgnoreCase)
             select $"{text.Item1}: \"{match.Value}\" → {word.Use}", "Players see these; use the project's own word:");
    }

    [Fact]
    public void EveryMistakeHasWords() => None(typeof(Mistakes).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => string.IsNullOrWhiteSpace((string)m.Invoke(null, m.GetParameters().Select(p => p.ParameterType == typeof(int) ? (object)2 : p.Name).ToArray())))
        .Select(m => m.Name), "Write these in Source/Core/Mistakes.cs:");

    // what's in the repository and the zip

    static readonly string[] Code = { ".cs", ".csproj", ".json", ".yaml", ".yml", ".txt" };
    static readonly string[] Named = { "README.md", "LICENSE", ".gitignore", ".gitattributes", ".everestignore", ".editorconfig", ".github/playback.webp" };

    [Fact]
    public void HoldsOnlyCodeAndTheReadme()
    {
        using var git = Process.Start(new ProcessStartInfo("git", "ls-files -co --exclude-standard") { WorkingDirectory = Root, RedirectStandardOutput = true })!;
        string[] files = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        git.WaitForExit();
        Assert.NotEmpty(files);
        None(files.Where(f => File.Exists(Path.Combine(Root, f)) && !Named.Contains(f) && !Code.Contains(Path.GetExtension(f).ToLowerInvariant())),
            "The mod ships no assets: use the game's own (GFX, MTN, SFX) or Draw. Documents other than the README stay out of the repository:");
    }

    [Fact]
    public void ZipHoldsOnlyTheModAndItsText() => Assert.Equal(@"..\everest.yaml;..\bin\**\*.*;..\Dialog\**\*.*",
        XDocument.Parse(Read("Source/StratJournal.csproj")).Descendants("ZippedFiles").Single().Value);
}
