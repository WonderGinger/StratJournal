namespace Celeste.Mod.StratJournal;

/// The words for a strat's mistakes, shown to its author in Studio, the game, log.txt and the strat checker.
public static class Mistakes
{
    /// `# @Txt, hi`: kind is Txt, kinds is Strat, Checkpoint, Category, Room, ...
    public static string UnknownKind(string kind, string kinds) => $"unknown kind {kind}. valid: {kinds}";
    /// `# @Text, hi, sde=below`: kind is Text, option is sde, options is at, side, x, y, for, until, lead (none for a kind without options)
    public static string UnknownOption(string kind, string option, string options) => $"unknown option {option}. valid: {options}";
    /// `# @Text, "hi` (the quote isn't closed) or `# @Text: hi` (no comma or space after the kind): kind is Text
    public static string Unreadable(string kind) => $"unable to read kind {kind}";
    /// `# @Room`: kind is Room
    public static string Empty(string kind) => $"{kind}: value required";
    /// `# @Marker, 1`: kind is Marker, numbers is x, y. For Zone, numbers is left, top, right, bottom
    public static string Missing(string kind, string numbers) => $"{kind}: missing value for {numbers}";
    /// `# @Text, hi, at=left`: name is at, value is left, allowed is top, bottom, center, player.
    /// `# @Speed, 8`: name is Speed, value is 8, allowed is > 0, < 5
    public static string WrongValue(string name, string value, string allowed) => $"{name}: invalid value {value}. valid: {allowed}";
    /// `# @Text, hi, for=1, for=2`: what is for. A second `# @Room` line: what is Room
    public static string Twice(string what) => $"{what}: duplicate keys";
    /// `# @Text, hi, for=30, until=Jump`
    public static string ForAndUntil() => $"choose either for or until";
    /// an annotation after the last input line
    public static string NoInputBelow() => $"no input found below this annotation";
    /// `# @Text, hi, until=Jump` without a Jump below it: label is Jump
    public static string NoLabelBelow(string label) => $"no label {label} found";
    /// `for=line` above a line that takes no frames
    public static string NeverShown() => $"annotation will never be shown";
    /// `# @Check, hi` without a `# range:`, `# until:` or `# fail:` on the same input line
    public static string NoFrameCheckerLine() => $"must be declared above a frame checker variable";
    /// results that are damaged or don't match the strat: file is experiment.csv or experiment_durations.csv
    public static string ResultsDontFit(string file) => $"{file}: results don't fit. re-run framechecker experiment with the latest .tas file";
    /// results in a folder with more than one strat: file is experiment.csv
    public static string ResultsShared(string file) => $"{file}: can't correlate result file to a strat - likely multiple .tas files are next to it";
    /// results that can't be opened: reason is the system's, like The process cannot access the file...
    public static string ResultsUnreadable(string reason) => $"can't open file. error message: {reason}";

    // around them
    /// the title of Studio's popup
    public static string StudioTitle() => $"Strat Definition Mistake";
    /// the last line of Studio's popup, when it can't show them all: more is how many are left
    public static string MoreInLog(int more) => $"{more} more ...";
    /// the game's popup for one mistake: mistake is strat.tas line 12: and its message
    public static string One(string mistake) => $"{mistake}";
    /// the game's popup for more: count is how many, first is strat.tas line 12: and its message
    public static string Several(int count, string first) => $"{count} mistakes\n{first}";
}
