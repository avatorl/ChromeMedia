// The app's end of the connection to Chrome. Every Chrome profile has its own relay, and each relay connects here.
using System.IO;
using System.IO.Pipes;

namespace Cr24Media.Core;

public sealed class Bridge : IDisposable
{
    // One connected profile.
    private sealed class Link(int number, NamedPipeServerStream pipe)
    {
        public readonly int Number = number;
        public readonly NamedPipeServerStream Pipe = pipe;
        public readonly SemaphoreSlim Writing = new(1);
        public IReadOnlyList<TabReport> Tabs = [];
    }

    private readonly List<Link> _links = [];
    private readonly CancellationTokenSource _stop = new();
    private EventWaitHandle? _ready;

    // Raised, on a background thread, when a profile connects, reports its tabs or disconnects.
    public event Action? Changed;

    // What all connected profiles reported last.
    public IReadOnlyList<ProfileReport> Profiles
    {
        get { lock (_links) return _links.OrderBy(l => l.Number).Select(l => new ProfileReport(l.Number, l.Tabs)).ToList(); }
    }

    // Opens the channel and tells waiting relays that the app is here.
    // Fails with an IOException or UnauthorizedAccessException if another program holds the channel.
    public void Start()
    {
        var first = OpenPipe();
        _ready = new EventWaitHandle(false, EventResetMode.ManualReset, Names.AppIsReady);
        _ready.Set();
        _ = Task.Run(() => AcceptAsync(first));
    }

    // Makes one free place for a relay. CurrentUserOnly keeps other users of the PC out.
    private static NamedPipeServerStream OpenPipe() => new(Names.Pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    // Lets relays in one after the other. There is always one free place.
    private async Task AcceptAsync(NamedPipeServerStream pipe)
    {
        while (true)
        {
            bool connected = false;
            try
            {
                await pipe.WaitForConnectionAsync(_stop.Token);
                connected = true;
            }
            catch (OperationCanceledException) { pipe.Dispose(); return; }
            // The relay gave up at the very moment it connected. Offer a new place.
            catch (IOException) { pipe.Dispose(); }
            if (connected) _ = ServeAsync(pipe);

            // Opening a place hardly ever fails. If it does, wait a little and try again instead of giving up for good.
            while (true)
                try { pipe = OpenPipe(); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    try { await Task.Delay(1000, _stop.Token); }
                    catch (OperationCanceledException) { return; }
                }
        }
    }

    // Receives the lists of one profile until it disconnects.
    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        Link link;
        lock (_links)
        {
            // The lowest free number, so a single profile is always number 1.
            int number = 1;
            while (_links.Any(l => l.Number == number)) number++;
            _links.Add(link = new Link(number, pipe));
        }
        try
        {
            Changed?.Invoke();
            while (await Frames.ReadAsync(pipe, _stop.Token) is { } message)
                if (Messages.ReadTabs(message) is { } tabs)
                {
                    lock (_links) link.Tabs = tabs;
                    Changed?.Invoke();
                }
        }
        // Chrome was closed, or the app is ending.
        catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
        lock (_links) _links.Remove(link);
        pipe.Dispose();
        if (!_stop.IsCancellationRequested) Changed?.Invoke();
    }

    // Sends a request about a tab to the extension of its profile. Messages.Write lists the requests; only "volume" has a
    // value. Returns false if that profile is no longer connected.
    public async Task<bool> AskAsync(int profile, string what, int tab, int? value = null)
    {
        Link? link;
        lock (_links) link = _links.Find(l => l.Number == profile);
        if (link == null) return false;
        // A relay that doesn't answer must not hold up the app for longer than this.
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await link.Writing.WaitAsync(patience.Token);
            try { await Frames.WriteAsync(link.Pipe, Messages.Write(what, tab, value), patience.Token); }
            finally { link.Writing.Release(); }
            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { return false; }
    }

    // Switches the signal off first, so that the relays wait quietly until the app returns.
    public void Dispose()
    {
        _ready?.Reset();
        _ready?.Dispose();
        _stop.Cancel();
        lock (_links) foreach (var link in _links) link.Pipe.Dispose();
    }
}
