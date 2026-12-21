using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Celeste.Mod.StratJournal;

/// Fetch Strats: the strats repository's latest release (Settings.Source) over HTTPS, away from the
/// game's thread, then checked and swapped in as the published folder on it (JournalFetch).
public static class StratFetch
{
    static readonly HttpClient http = Client();

    static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("StratJournal");
        return client;
    }

    static StratJournalSettings Settings => StratJournalModule.Settings;

    public static bool Busy { get; private set; }

    /// "Last fetched" and the day a fetch last put strats in place, or "Never fetched" before the first.
    public static string LastFetch() => Settings.LastFetch is DateTime last
        ? $"{Dialog.Clean(DialogIds.LastFetchId)} {last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
        : Dialog.Clean(DialogIds.NeverFetchedId);

    /// What the last fetch said, for Mod Options opened after it.
    public static string Said { get; private set; }

    /// At launch, with no published strats yet: a first fetch, so a new player has strats without
    /// looking for the button.
    public static void StartIfEmpty()
    {
        if (JournalFetch.Empty(StratJournalManager.FetchedPath)) Start(_ => { });
    }

    /// Fetches in the background; `done` gets what to show, on the game's thread.
    public static void Start(Action<string> done)
    {
        if (Busy) return;
        string url = JournalFetch.ReleaseUrl(Settings.Source);
        if (url == null)
        {
            Logger.Warn(StratJournalManager.Tag, $"Source \"{Settings.Source}\" isn't a GitHub repository like owner/name");
            done(Dialog.Clean(DialogIds.FetchFailedId));
            return;
        }
        Busy = true;
        string published = StratJournalManager.FetchedPath, release = JournalFetch.ReleasePath(published);
        Task.Run(async () =>
        {
            string problem;
            bool missing = false;
            // anything that goes wrong away from the game's thread ends the fetch, said in the log
            try { (problem, missing) = await Download(url, release); }
            catch (Exception e) { problem = $"{e.GetType().Name}: {e.Message}"; }
            await MainThreadHelper.Schedule(() => done(Said = Finish(url, problem, missing, release, published)));
        });
    }

    // the release unpacked beside the published folder: the problem (and whether there's no
    // release at all), or null
    static async Task<(string Problem, bool Missing)> Download(string url, string release)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.NotFound) return ("no release with a strats.zip", true);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return ("redirected away from HTTPS", false);
        if (response.Content.Headers.ContentLength > JournalFetch.MaxBytes) return ("the release is too big", false);
        string zip = release + ".zip";
        // the saves folder has none of the journal's files yet on a first start
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        try
        {
            await using (var file = File.Create(zip))
                await response.Content.CopyToAsync(file);
            await using var read = File.OpenRead(zip);
            return (JournalFetch.Unpack(read, release), false);
        }
        finally { File.Delete(zip); }
    }

    // on the game's thread: the manifest, then the swap and a reload; what to show
    static string Finish(string url, string problem, bool missing, string release, string published)
    {
        Busy = false;
        try
        {
            Version needs = null;
            if (problem == null && JournalFetch.MinVersion(release, out problem) is Version min && min > StratJournalModule.Instance.Metadata.Version)
                needs = min;
            if (problem != null || needs != null)
            {
                if (problem != null) Logger.Warn(StratJournalManager.Tag, $"Fetching {url}: {problem}");
                else Logger.Warn(StratJournalManager.Tag, $"Fetching {url}: the strats need Strat Journal {needs} or later");
                if (Directory.Exists(release)) Directory.Delete(release, recursive: true);
                return Dialog.Clean(needs != null ? DialogIds.FetchNeedsUpdateId : missing ? DialogIds.FetchNoneId : DialogIds.FetchFailedId);
            }
            var changes = JournalFetch.Compare(published, release);
            JournalFetch.Swap(release, published);
            Settings.LastFetch = DateTime.Now;
            StratJournalModule.Instance.SaveSettings();
            StratJournalManager.Reload();
            return changes.Any
                ? $"{Dialog.Clean(DialogIds.FetchedId)} {changes.Added} new, {changes.Updated} updated, {changes.Removed} removed"
                : Dialog.Clean(DialogIds.FetchUpToDateId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(StratJournalManager.Tag, $"Fetching {url}: {e.Message}");
            return Dialog.Clean(DialogIds.FetchFailedId);
        }
    }
}
