using System;
using System.IO;

internal static class CrossRecordingTest
{
    private static void Expect(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    static void Main()
    {
        string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        string cross = Path.Combine(temp, "Cross");
        string original = Path.Combine(cross, "icreate");
        string coach = Path.Combine(cross, "coach", "keep.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(coach));
            File.WriteAllText(coach, "keep");
            Expect(CrossRecording.Read(cross) == CrossRecording.State.Unknown, "missing component");
            Directory.CreateDirectory(Path.Combine(original, "icreate-lol"));
            File.WriteAllText(Path.Combine(original, "icreate32.dll"), "fixture");
            Expect(CrossRecording.Read(cross) == CrossRecording.State.Unknown, "incomplete installation");
            File.WriteAllText(Path.Combine(original, @"icreate-lol\icreateLol.exe"), "sample");
            Expect(CrossRecording.Read(cross) == CrossRecording.State.Present, "recognize iCreate");
            CrossRecording.Rename(cross, false);
            Expect(!Directory.Exists(original) && File.ReadAllText(coach) == "keep", "keep coach intact");
            Directory.CreateDirectory(original);
            Expect(CrossRecording.Read(cross) == CrossRecording.State.Conflict, "detect update");
            bool refused = false;
            try { CrossRecording.Rename(cross, true); }
            catch (InvalidOperationException) { refused = true; }
            Expect(refused && Directory.Exists(Path.Combine(cross, CrossRecording.Backup)), "never overwrite update");
            Directory.Delete(original);
            CrossRecording.Rename(cross, true);
            Expect(File.ReadAllText(Path.Combine(original, @"icreate-lol\icreateLol.exe")) == "sample" &&
                File.ReadAllText(coach) == "keep", "restore original");
        }
        finally { Directory.Delete(temp, true); }
    }
}
