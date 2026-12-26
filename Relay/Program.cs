// Passes messages between the extension in Chrome and the ChromeMedia app.
// Chrome starts this program and ends the connection when Chrome or the extension stops; the app comes and goes on its own.
// While the app isn't running, the relay just waits for it and remembers the newest list of tabs.
// It writes nothing to a file or log, and nothing but messages to its output, because Chrome reads that.
using System.IO.Pipes;
using ChromeMedia.Core;

Stream fromChrome = Console.OpenStandardInput(), toChrome = Console.OpenStandardOutput();
// Only one message at a time may be written to the app.
var writing = new SemaphoreSlim(1);
byte[]? newest = null;
NamedPipeClientStream? app = null;

_ = Task.Run(KeepAppConnected);

// Chrome -> app. When Chrome closes the connection, the program ends, and the waiting task below ends with it.
try
{
    while (await Frames.ReadAsync(fromChrome) is { } message)
    {
        await writing.WaitAsync();
        try
        {
            // Every message is a complete list, so an app that connects later only needs the last one.
            newest = message;
            if (app != null) await Frames.WriteAsync(app, message);
        }
        // The app has just closed. KeepAppConnected notices that too and waits for it to return.
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        finally { writing.Release(); }
    }
}
// Chrome stopped in the middle of a message. There is nobody left to work for.
catch (Exception e) when (e is IOException or InvalidDataException) { }

// Waits for the app, connects to it, and passes on what it asks for (app -> Chrome) until it closes. Then waits again.
async Task KeepAppConnected()
{
    using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Names.AppIsReady);
    while (true)
    {
        // The app switches this signal on. Looking every 30 seconds as well costs nothing and covers a missed signal.
        ready.WaitOne(TimeSpan.FromSeconds(30));
        var pipe = new NamedPipeClientStream(".", Names.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(500);
            await writing.WaitAsync();
            try
            {
                app = pipe;
                if (newest != null) await Frames.WriteAsync(pipe, newest);
            }
            finally { writing.Release(); }
            while (await Frames.ReadAsync(pipe) is { } request) await Frames.WriteAsync(toChrome, request);
        }
        catch (TimeoutException)
        {
            // The signal is on but nobody answers: the app was stopped by force and could not switch it off itself.
            ready.Reset();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }

        await writing.WaitAsync();
        app = null;
        writing.Release();
        pipe.Dispose();
        // A short pause, so that an app that refuses the connection can't keep this loop spinning.
        await Task.Delay(1000);
    }
}
