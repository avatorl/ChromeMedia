// The form in which messages travel between Chrome, the relay and the app: four bytes with the length, then the text (JSON).
// Chrome prescribes this form for its side; the app's side uses the same one, so the relay can pass messages on unread.
// The relay and the app both contain this file.
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;

namespace Cr24Media.Core;

// Names that the relay and the app must agree on. They contain the number of the Windows sign-in session, so that two
// people signed in to the same PC don't get in each other's way.
internal static class Names
{
    private static readonly int Session = GetSession();
    // Empty in normal use. Tests set this variable to get a channel of their own, apart from the app and the relays in real
    // use. A test copy of the app also keeps its own settings and leaves Chrome's registration alone.
    public static readonly string Test = Environment.GetEnvironmentVariable("CR24MEDIA_TEST") ?? "";

    // The channel ("named pipe") between the relay and the app.
    public static string Pipe => $"Cr24Media.Relay.{Session}{Test}";

    // The signal that is on while the app is running, so that a waiting relay needs no processor time.
    public static string AppIsReady => @"Local\Cr24Media.Ready" + Test;

    // Asks Windows for the number of the sign-in session in which this program runs.
    private static int GetSession()
    {
        using var me = Process.GetCurrentProcess();
        return me.SessionId;
    }
}

// Reads and writes the messages themselves.
internal static class Frames
{
    // Far more than any real list of tabs. A larger number means that the two sides are out of step.
    private const int Largest = 8 * 1024 * 1024;

    // Reads one message. Returns nothing when the other side has closed the connection.
    public static async Task<byte[]?> ReadAsync(Stream from, CancellationToken stop = default)
    {
        var head = new byte[4];
        int got = await from.ReadAtLeastAsync(head, 4, throwOnEndOfStream: false, stop);
        if (got == 0) return null;
        if (got < 4) throw new EndOfStreamException("The connection ended in the middle of a message.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(head);
        if (length is < 0 or > Largest) throw new InvalidDataException($"A message claims to be {length} bytes long.");
        var body = new byte[length];
        await from.ReadExactlyAsync(body, stop);
        return body;
    }

    // Writes one message in a single piece, so that it can't arrive mixed up with another one.
    public static async Task WriteAsync(Stream to, byte[] body, CancellationToken stop = default)
    {
        var whole = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(whole, body.Length);
        body.CopyTo(whole, 4);
        await to.WriteAsync(whole, stop);
        await to.FlushAsync(stop);
    }
}
