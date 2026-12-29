using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Celeste.Mod.StratJournal;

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

    public static string LastFetch() => Settings.LastFetch is DateTime last
        ? $"{Dialog.Clean(DialogIds.LastFetchId)} {last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
        : Dialog.Clean(DialogIds.NeverFetchedId);

    public static string Said { get; private set; }

    public static void StartIfEmpty()
    {
        if (JournalFetch.Empty(StratList.FetchedPath)) Start(_ => { });
    }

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
        string published = StratList.FetchedPath, release = JournalFetch.ReleasePath(published);
        Task.Run(async () =>
        {
            string problem;
            bool missing = false;
            try { (problem, missing) = await Download(url, release); }
            // nothing else would report it from this thread
            catch (Exception e) { problem = $"{e.GetType().Name}: {e.Message}"; }
            await MainThreadHelper.Schedule(() => done(Said = Finish(url, problem, missing, release, published)));
        });
    }

    static async Task<(string Problem, bool Missing)> Download(string url, string release)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.NotFound) return ("no release with a strats.zip", true);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return ("redirected away from HTTPS", false);
        if (response.Content.Headers.ContentLength > JournalFetch.MaxBytes) return ("the release is too big", false);
        string zip = release + ".zip";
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
                JournalFetch.Delete(release);
                return Dialog.Clean(needs != null ? DialogIds.FetchNeedsUpdateId : missing ? DialogIds.FetchNoneId : DialogIds.FetchFailedId);
            }
            var changes = JournalFetch.Compare(published, release);
            JournalFetch.Swap(release, published);
            Settings.LastFetch = DateTime.Now;
            StratJournalModule.Instance.SaveSettings();
            StratList.Reload();
            return changes.Any
                ? StratText.Words(DialogIds.FetchedId, changes.Added, changes.Updated, changes.Removed)
                : Dialog.Clean(DialogIds.FetchUpToDateId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Warn(StratJournalManager.Tag, $"Fetching {url}: {e.Message}");
            return Dialog.Clean(DialogIds.FetchFailedId);
        }
    }
}
