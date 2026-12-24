using System.Net.Http.Json;
using System.Text.Json.Serialization;
using RemoteJobs.Fetcher.Models;

namespace RemoteJobs.Fetcher.Filtering;

internal static class SnippetComparison
{
    private sealed record Job(long Id, string Title, [property: JsonPropertyName("description_text")] string? Description);
    private sealed record Sample(int Size, [property: JsonPropertyName("refreshed_at")] string RefreshedAt);
    private sealed record Page(Sample Sample, Job[] Jobs, [property: JsonPropertyName("next_cursor")] string? NextCursor);

    public static async Task RunAsync(HttpClient http)
    {
        const string endpoint = "https://api.thejobsapi.com/v1/demo/jobs?limit=100";
        var seen = new HashSet<long>();
        Sample? sample = null;
        string? cursor = null;
        int compared = 0, missed = 0;
        var changes = new Dictionary<(WorkMode From, WorkMode To), int>();

        do
        {
            var url = cursor == null ? endpoint : endpoint + "&cursor=" + Uri.EscapeDataString(cursor);
            var page = await http.GetFromJsonAsync<Page>(url) ?? throw new InvalidDataException("Empty sample.");
            sample ??= page.Sample;
            if (sample != page.Sample || page.Jobs.Length == 0)
                throw new InvalidDataException("Sample changed or incomplete. Try again.");

            foreach (var job in page.Jobs)
            {
                if (!seen.Add(job.Id))
                    throw new InvalidDataException("Repeated sample posting.");
                if (job.Description is not { Length: > 500 } text) continue;
                compared++;
                // Hold the trust tier constant so the only difference is the missing text.
                const RemoteTrust trust = RemoteTrust.RequiresExplicitRemoteMatch;
                var snippet = RemoteRejectFilter.Classify(trust, job.Title + " " + text[..500]);
                var full = RemoteRejectFilter.Classify(trust, job.Title + " " + text);
                if (snippet == full) continue;
                var key = (snippet, full);
                changes[key] = changes.GetValueOrDefault(key) + 1;
                if (snippet == WorkMode.Remote && full is WorkMode.Hybrid or WorkMode.Onsite)
                {
                    missed++;
                    Console.WriteLine($"Posting {job.Id}: Remote -> {full}");
                }
            }
            cursor = page.NextCursor;
        } while (cursor != null && seen.Count < sample.Size);

        if (seen.Count != sample.Size) throw new InvalidDataException("Incomplete sample.");
        Console.WriteLine($"US sample {sample.RefreshedAt}: compared {compared} descriptions over 500 characters.");
        foreach (var (modes, count) in changes)
            Console.WriteLine($"{modes.From} -> {modes.To}: {count}");
        Console.WriteLine($"Remote snippets with hybrid or onsite signals later in the text: {missed}");
    }
}
