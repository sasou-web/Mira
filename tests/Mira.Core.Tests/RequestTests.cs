using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Mira.Core;
using static TestSupport;

/// <summary>
/// Mira's requests to Jellyfin as Windows and the Mac share them (JellyfinClient): answers read off the window's thread,
/// JSON asked compressed, totals asked only where they are read, Users/Me once for all its readers. Free of WPF.
/// </summary>
internal static class RequestTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        static JellyfinClient Client(Func<HttpRequestMessage, Task<HttpResponseMessage>> send, TimeSpan? kept = null) =>
            new(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(send)) { MeKept = kept ?? TimeSpan.FromSeconds(30) };

        await Test("Jellyfin : le JSON d’une réponse est lu hors du fil de la fenêtre, l’appelant revient sur le sien", async () =>
        {
            using var window = new WindowThread();
            using var client = Client(async _ =>
            {
                // Jellyfin answers from another machine: later, on a thread of the pool.
                await Task.Delay(20).ConfigureAwait(false);
                return JsonResponse(new { Name = "x" });
            });
            var (read, back) = await window.Run(async () => { var answer = await client.GetAsync<ReadOn>("Items/x"); return (answer, Environment.CurrentManagedThreadId); });
            Assert(read.Thread != window.ThreadId && read.Context is not WindowThread, "The JSON was read on the window's thread");
            Assert(back == window.ThreadId, $"The caller came back on thread {back}, not the window's {window.ThreadId}");
        });

        await Test("Jellyfin : réponses JSON demandées compressées (gzip, Brotli) et lues ; téléchargement, image et sous-titre jamais", async () =>
        {
            var accepted = new ConcurrentDictionary<string, string>();
            var coding = "gzip";
            using var client = Client(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                var asks = string.Join(", ", request.Headers.AcceptEncoding.Select(x => x.Value));
                accepted[path] = asks;
                if (path == "/Items/t/Download")
                {
                    var file = new ByteArrayContent(new byte[24]);
                    file.Headers.ContentType = new("video/webm"); file.Headers.ContentRange = new(1000, 1023, 1024);
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = file });
                }
                if (path.StartsWith("/Items/t/Images/", StringComparison.Ordinal) || path.StartsWith("/Videos/", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
                object body = path switch
                {
                    "/Items/t/Collections" => new { Items = new object[] { new { Id = "c1", Name = "Saga", Type = "BoxSet" } }, TotalRecordCount = 1 },
                    _ => new { Items = new object[] { new { Id = "r1", Name = "Reprise", Type = "Movie" } }, TotalRecordCount = 1 },
                };
                return Task.FromResult(asks.Length == 0 ? JsonResponse(body) : Encoded(body, coding));
            });
            var resumed = await client.ResumeAsync();
            Assert(resumed.Items.Single().Id == "r1" && accepted["/UserItems/Resume"] == "gzip, br", "gzip: " + accepted["/UserItems/Resume"]);
            coding = "br";
            Assert((await client.CollectionsOfAsync("t"))!.SetEquals(["c1"]), "Brotli: the collections of a title");
            Assert(await client.SagaAsync("t") is { Box.Id: "c1", Items: [{ Id: "r1" }] }, "Brotli: a saga and its titles");
            coding = "identity";
            Assert((await client.NextUpAsync()).Items.Single().Id == "r1", "identity: read as it is");
            coding = "zstd";
            await Throws<IOException>(() => client.NextUpAsync());
            using (var download = await client.DownloadAsync("t", 1000))
                Assert(download.StatusCode == HttpStatusCode.PartialContent && download.Content.Headers.ContentRange?.From == 1000 && download.Content.Headers.ContentLength == 24
                    && accepted["/Items/t/Download"] == "", "A download asks nothing compressed, its range and length stay: " + accepted["/Items/t/Download"]);
            Assert((await client.ImageAsync("t", "Primary", 300)).Length == 3 && accepted["/Items/t/Images/Primary"] == "", "A picture asks nothing compressed");
            Assert((await client.SubtitleFileAsync("t", "s", 2, "srt")).Length == 3 && accepted.Single(x => x.Key.StartsWith("/Videos/", StringComparison.Ordinal)).Value == "", "A subtitle asks nothing compressed");
        });

        await Test("Jellyfin : Reprendre, À suivre et les rangées de l’accueil sans total (enableTotalRecordCount=false) ; la grille garde le sien", async () =>
        {
            var urls = new ConcurrentQueue<string>();
            using var client = Client(request =>
            {
                var url = request.RequestUri!.PathAndQuery; urls.Enqueue(url);
                if (!url.StartsWith("/Items?", StringComparison.Ordinal)) return Task.FromResult(JsonResponse(new { Items = Array.Empty<object>(), TotalRecordCount = 0 }));
                int Number(string name) => int.Parse(Regex.Match(url, $"[?&]{name}=(\\d+)").Groups[1].Value);
                var start = Number("startIndex");
                var items = Enumerable.Range(start, Math.Clamp(700 - start, 0, Number("limit"))).Select(i => new { Id = $"t{i}", Name = $"T{i}", Type = "Movie" }).ToArray();
                // Jellyfin 12.1 without a count: the total is the titles it sends.
                return Task.FromResult(JsonResponse(new { Items = items, TotalRecordCount = url.Contains("&enableTotalRecordCount=false") ? items.Length : 700 }));
            });
            async Task<List<string>> Asked(Func<Task> act) { urls.Clear(); await act(); return [.. urls]; }
            Assert(await Asked(() => client.ResumeAsync()) is [var resume] && resume.StartsWith("/UserItems/Resume?") && resume.EndsWith("&enableTotalRecordCount=false"), "Resume: " + string.Join(" ", urls));
            Assert(await Asked(() => client.NextUpAsync()) is [var next] && next.StartsWith("/Shows/NextUp?") && next.Contains("&disableFirstEpisode=true&") && next.EndsWith("&enableTotalRecordCount=false"), "NextUp: " + string.Join(" ", urls));
            ItemsResult? result = null;
            Assert(await Asked(async () => result = await client.BrowseAsync(limit: 30, everyTitle: true, counted: false)) is [var row] && row.EndsWith("&collapseBoxSetItems=false&enableTotalRecordCount=false") && result!.Items.Count == 30, "A row of Home: " + string.Join(" ", urls));
            Assert(await Asked(async () => result = await client.BrowseAsync(limit: 60)) is [var grid] && !grid.Contains("enableTotalRecordCount") && result!.TotalRecordCount == 700, "The grid pages on its total: " + string.Join(" ", urls));
            Assert((await Asked(async () => result = await client.BrowseAsync(limit: 650, counted: false))).Count == 2 && result!.Items.Count == 650, "Without a total, a full page asks the next: " + string.Join(" ", urls));
            Assert((await Asked(async () => result = await client.BrowseAsync(start: 680, limit: 650, counted: false))).Count == 1 && result!.Items.Count == 20, "Without a total, a short page is the last: " + string.Join(" ", urls));
            Assert((await Asked(async () => result = await client.BrowseAsync(limit: 650))).Count == 2 && result!.Items.Count == 650 && result.TotalRecordCount == 700, "Counted: as before");
        });

        await Test("Jellyfin : un compte renommé donne son nouveau nom à sa session, une fois ; un autre compte, une erreur ou le même nom n’y changent rien", async () =>
        {
            var body = """{"Id":"user-1","Name":"Alice"}"""; var status = HttpStatusCode.OK;
            using var client = Client(_ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") }), TimeSpan.Zero);
            Assert(await client.RenamedAsync() is null && client.Connection.UserName == "Alice", "Not renamed");
            body = """{"Id":"user-1","Name":"Alicia"}""";
            Assert(await client.RenamedAsync() == "Alicia" && client.Connection is { UserName: "Alicia", UserId: "user-1", Token: "secret" }, "Renamed: " + client.Connection.UserName);
            Assert(await client.RenamedAsync() is null, "Said once");
            body = """{"Id":"user-2","Name":"Sam"}"""; Assert(await client.RenamedAsync() is null && client.Connection.UserName == "Alicia", "Someone else's name");
            body = """{"Id":"user-1"}"""; Assert(await client.RenamedAsync() is null, "Without a name");
            status = HttpStatusCode.ServiceUnavailable; Assert(await client.RenamedAsync() is null && client.Connection.UserName == "Alicia", "Jellyfin starting");
        });
        await Test("Jellyfin : Users/Me une fois pour tous ses lecteurs, gardé 30 s ; oublié sur un 401, une photo, une connexion ; exact pour la session et la sécurité", async () =>
        {
            var me = 0; var status = HttpStatusCode.OK; var tag = "a"; var admin = true; var subtitles = true; string? photoTag = null;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var client = Client(async request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/Users/Me")
                {
                    Interlocked.Increment(ref me);
                    await gate.Task;
                    return status != HttpStatusCode.OK ? new HttpResponseMessage(status)
                        : JsonResponse(new { Id = "user-1", PrimaryImageTag = tag, Policy = new { IsAdministrator = admin, EnableCollectionManagement = true, EnableSubtitleManagement = subtitles } });
                }
                if (path == "/Users/user-1/Images/Primary")
                {
                    if (request.Method != HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.NoContent);
                    photoTag = Regex.Match(request.RequestUri.Query, "[?&]tag=([^&]+)").Groups[1].Value;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
                }
                // The extension gives « Manage subtitles » to a « Can download » profile before it answers.
                if (path == "/Mira/torlink") { subtitles = true; return JsonResponse(new { }); }
                if (path == "/Users/AuthenticateByName") return JsonResponse(new { AccessToken = "token-2", User = new { Id = "user-1", Name = "Alice" } });
                return new HttpResponseMessage(path == "/Items/gone" ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound);
            });
            // The first seconds: every reader at once, one request.
            var rights = client.CollectionRightsAsync(); var isAdmin = client.IsAdministratorAsync(); var photo = client.PhotoAsync(64); var subtitleRight = client.CanManageSubtitlesAsync();
            await Task.Delay(50);
            gate.SetResult();
            Assert(await rights != TitleCollections.Rights.None && await isAdmin == true && (await photo)!.Length == 3 && photoTag == "a" && await subtitleRight == true, "Each reader its answer");
            Assert(me == 1, $"Users/Me asked {me} times for four readers at once");
            Assert(await client.IsAdministratorAsync() == true && await client.CollectionRightsAsync() != TitleCollections.Rights.None && me == 1, "Kept: " + me);
            Assert(await client.IsAdministratorAsync(exact: true) == true && me == 2, "exact asks again: " + me);
            Assert(await client.SessionValidAsync() && me == 3, "The session's check always asks: " + me);
            // A new photo: its new tag read.
            tag = "b"; await client.SetPhotoAsync([9]);
            Assert(await client.PhotoAsync(64) is { Length: 3 } && photoTag == "b" && me == 4, $"After a new photo: tag {photoTag}, {me} requests");
            // The session ended (any 401): what was kept goes.
            await Throws<UnauthorizedAccessException>(() => client.GetAsync<ItemsResult>("Items/gone"));
            Assert(await client.IsAdministratorAsync() == true && me == 5, "After a 401: " + me);
            // An error is never kept.
            status = HttpStatusCode.InternalServerError;
            Assert(await client.IsAdministratorAsync(exact: true) is null && me == 6, "An error: no answer");
            status = HttpStatusCode.OK;
            Assert(await client.IsAdministratorAsync() == true && me == 7, "The error was kept: " + me);
            await client.LoginAsync("Alice", "secret");
            Assert(await client.IsAdministratorAsync() == true && me == 8, "Signed in again: nothing kept of the token before: " + me);
            // One reader that stops waiting stops nobody else.
            gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var stop = new CancellationTokenSource())
            {
                var first = client.IsAdministratorAsync(stop.Token, exact: true); var second = client.IsAdministratorAsync();
                stop.Cancel();
                await Throws<OperationCanceledException>(() => first);
                gate.SetResult();
                Assert(await second == true && me == 9, "The other reader, one request: " + me);
            }
            // A right given by the extension's relay: read again, never the one kept.
            admin = false; subtitles = false;
            Assert(await client.IsAdministratorAsync(exact: true) == false && me == 10, "No longer administrator");
            Assert(await client.CanManageSubtitlesAsync() == true && me == 11, "Manage subtitles given just now: " + me);
            // Kept for no time: each reader asks.
            me = 0;
            using var always = Client(_ => { Interlocked.Increment(ref me); return Task.FromResult(JsonResponse(new { Policy = new { IsAdministrator = true } })); }, TimeSpan.Zero);
            await always.IsAdministratorAsync(); await always.IsAdministratorAsync();
            Assert(me == 2, "MeKept zero: " + me);
        });
    }

    /// <summary>JSON as Jellyfin sends it compressed (Content-Encoding); « identity » or an unknown one: as it is.</summary>
    private static HttpResponseMessage Encoded(object value, string coding)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(value);
        var bytes = json;
        if (coding is "gzip" or "br")
        {
            using var packed = new MemoryStream();
            using (Stream writer = coding == "br" ? new BrotliStream(packed, CompressionLevel.Fastest, true) : new GZipStream(packed, CompressionLevel.Fastest, true)) writer.Write(json);
            bytes = packed.ToArray();
        }
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new("application/json") { CharSet = "utf-8" };
        content.Headers.ContentEncoding.Add(coding);
        return new(HttpStatusCode.OK) { Content = content };
    }

    /// <summary>Where a JSON value was read: the thread, and its context.</summary>
    [JsonConverter(typeof(ReadOnConverter))]
    private sealed record ReadOn(int Thread, SynchronizationContext? Context);
    private sealed class ReadOnConverter : JsonConverter<ReadOn>
    {
        public override ReadOn Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            reader.Skip();
            return new(Environment.CurrentManagedThreadId, SynchronizationContext.Current);
        }
        public override void Write(Utf8JsonWriter writer, ReadOn value, JsonSerializerOptions options) => writer.WriteNullValue();
    }

    /// <summary>A window's thread: one thread, whose context runs what is posted to it, in order (as WPF's and Avalonia's).</summary>
    private sealed class WindowThread : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = new();
        private readonly Thread _thread;
        public int ThreadId => _thread.ManagedThreadId;
        public WindowThread()
        {
            _thread = new Thread(() => { SetSynchronizationContext(this); foreach (var (work, state) in _queue.GetConsumingEnumerable()) work(state); }) { IsBackground = true };
            _thread.Start();
        }
        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));
        public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();
        public override SynchronizationContext CreateCopy() => this;
        /// <summary><paramref name="work"/> started on this thread, as a click would.</summary>
        public Task<T> Run<T>(Func<Task<T>> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(async _ => { try { done.SetResult(await work()); } catch (Exception ex) { done.SetException(ex); } }, null);
            return done.Task;
        }
        public void Dispose() => _queue.CompleteAdding();
    }
}
