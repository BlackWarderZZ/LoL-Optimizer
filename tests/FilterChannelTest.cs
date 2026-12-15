using System;
using System.Linq;

// Parses NVIDIA message bus logs. Read-only: never opens the driver settings for writing.
internal static class FilterChannelTest
{
    private static void Expect(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    private const string Start = "2026-01-02T10:00:00.000+0800 [0001](I): \tNvMessageBusBroadcast logging initialized.";
    private const string QQ = "2026-01-02T10:00:01.250+0800 [0001](I): MessageBusBroadcast \tAccepting join from: Ansel:NvCamera on connection 111, session: 1, is elevated: no, user: S-1-5-21-1, pid: 4321, protocol version: 3";
    private const string Control = "2026-01-02T10:00:01.300+0800 [0001](I): MessageBusBroadcast \tAccepting join from: Ansel:NvCameraControl on connection 999, session: 1, is elevated: no, user: S-1-5-21-1, pid: 77, protocol version: 3";
    private const string Game = "2026-01-02T10:05:00.000+0800 [0001](W): MessageBusBroadcast \tReceived duplicate JOIN from Ansel:NvCamera on 222. Rejecting.";
    private const string GameLeft = "2026-01-02T10:05:00.001+0800 [0001](I): MessageBusBroadcast \tClient disconnected on connection 222";
    private const string QQLeft = "2026-01-02T10:06:00.000+0800 [0001](I): MessageBusBroadcast \tClient disconnected on connection 111";

    static void Main()
    {
        Expect(FilterChannel.Parse(new[] { Start, Control }) == null, "overlay itself is not a holder");
        var holder = FilterChannel.Parse(new[] { Start, QQ, Control, Game, GameLeft });
        Expect(holder != null && holder.Pid == 4321 && holder.Rejections == 1, "first program keeps the filter, game rejected");
        Expect(holder.Joined.UtcDateTime == new DateTime(2026, 1, 2, 2, 0, 1, 250), "join time with +0800 offset");
        Expect(FilterChannel.Parse(new[] { Start, QQ, Game, GameLeft, QQLeft }) == null, "free after the holder quits");
        Expect(FilterChannel.Parse(new[] { Start, QQ, Start }) == null, "bus restart clears the holder");
        Console.WriteLine("INFO known programs: " + String.Join(", ", FilterChannel.KnownPrograms()));
        try
        {
            var now = FilterChannel.Current();
            Console.WriteLine("INFO this PC: " + (now == null ? "free" : now.Name + ", rejected " + now.Rejections));
        }
        catch (System.IO.IOException) { Console.WriteLine("INFO this PC: no NVIDIA App log"); }
    }
}
