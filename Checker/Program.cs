using System;
using System.IO;
using Celeste.Mod.StratJournal;

if (args.Length != 1 || !Directory.Exists(args[0]))
{
    Console.Error.WriteLine("usage: Checker <the strats repository's folder>");
    return 2;
}
bool github = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
var mistakes = StratChecker.Check(Path.GetFullPath(args[0]), BaseGame.Load());
foreach (var mistake in mistakes) Console.WriteLine(github ? mistake.ForGitHub() : mistake.ToString());
Console.WriteLine(mistakes.Count == 0 ? "No mistakes." : $"{mistakes.Count} mistake{(mistakes.Count == 1 ? "" : "s")}.");
return mistakes.Count == 0 ? 0 : 1;
