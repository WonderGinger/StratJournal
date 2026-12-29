namespace Celeste.Mod.StratJournal;

public static class Mistakes
{
    public static string UnknownKind(string kind, string kinds) => $"unknown kind {kind}. valid: {kinds}";
    public static string UnknownOption(string kind, string option, string options) => $"unknown option {option}. valid: {options}";
    public static string Unreadable(string kind) => $"unable to read kind {kind}";
    public static string Empty(string kind) => $"{kind}: value required";
    public static string Missing(string kind, string numbers) => $"{kind}: missing value for {numbers}";
    public static string WrongValue(string name, string value, string allowed) => $"{name}: invalid value {value}. valid: {allowed}";
    public static string Twice(string what) => $"{what}: duplicate keys";
    public static string ForAndUntil() => $"choose either for or until";
    public static string NoInputBelow() => $"no input found below this annotation";
    public static string NoLabelBelow(string label) => $"no label {label} found";
    public static string NoFrameCheckerLine() => $"must be declared above a frame checker variable";
    public static string ResultsDontFit(string file) => $"{file}: results don't fit. re-run framechecker experiment with the latest .tas file";
    public static string ResultsShared(string file) => $"{file}: can't correlate result file to a strat - likely multiple .tas files are next to it";
    public static string ResultsUnreadable(string reason) => $"can't open file. error message: {reason}";

    public static string StudioTitle() => $"Strat Definition Mistake";
    public static string MoreInLog(int more) => $"{more} more ...";
    public static string One(string mistake) => $"{mistake}";
    public static string Several(int count, string first) => $"{count} mistakes\n{first}";
}
