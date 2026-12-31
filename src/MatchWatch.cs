using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Records the frames of a running match and keeps a report of it. Frame statistics are calculated after play.
internal sealed partial class PreloadWindow
{
    private FrameRecorder recorder;
    // Process key of the match being followed, empty between matches.
    private string followed = "", followedGame;
    private Dictionary<string, object> followedWith;
    private MatchMachine machine;
    private int ticks;

    private void WatchFrames()
    {
        try
        {
            if (followed != "")
            {
                // Binding succeeds some time after the start, so it is noted whenever it is seen.
                if (followed == coachKey && DateTime.UtcNow >= nextCoachRead && PauseForCoach(followed)) return;
                var m = machine;
                if (m != null && recorder != null && ui.RecordFrames) m.QueueSample(++ticks % 8 == 0, message => WebLog.Add(message));
                if (bindThread.Checked && Tone(affinityStatus.DotColor) == "ok") followedWith["bound"] = true;
                if (MatchResources.ProcessKey(Int32.Parse(followed.Split(':')[0]), followedGame) != followed) FinishMatch();
                return;
            }
            if (!ui.RecordFrames && !coachPaused) return;
            string key = RunningMatch();
            if (PauseForCoach(key) || !ui.RecordFrames || key == "") return;
            int pid = Int32.Parse(key.Split(':')[0]);
            followed = key;
            followedGame = directory.Text;
            followedWith = new Dictionary<string, object>
            {
                { "app", Version }, { "preload", automatic.Checked }, { "bind", bindThread.Checked }, { "bound", false }, { "core", SelectedCoreIndex() },
                { "boost", bindThread.Checked && boostPriority.Checked }, { "display", MatchLogs.Display() }
            };
            int problem;
            recorder = FrameRecorder.Start(pid, FrameRecorder.Session, out problem);
            // The game's own log still gives an average every ten seconds.
            if (recorder == null) WebLog.Add("frames: Windows error " + problem);
            ticks = 0;
            StartMachine(key, SelectedCoreIndex());
        }
        catch (Win32Exception) { }
        catch (InvalidOperationException) { }
    }

    // Windows takes about 0.2 s to prepare its counters.
    private async void StartMachine(string key, int core)
    {
        try
        {
            string game = followedGame;
            var sample = await Task.Run(() => new { close = MatchMachine.CloseLobby(game), computer = new MatchMachine(core) });
            if (followed == key && machine == null && !IsDisposed)
            {
                machine = sample.computer;
                if (sample.close.HasValue) followedWith["closeLobby"] = sample.close.Value;
            }
            else sample.computer.Dispose();
        }
        catch (Exception ex) { WebLog.Add("machine: " + ex.Message); }
    }

    private async void FinishMatch()
    {
        var ended = recorder;
        string game = followedGame;
        DateTime started = MatchStart(followed);
        var with = followedWith;
        var computer = machine;
        recorder = null;
        machine = null;
        followed = "";
        try
        {
            await Task.Factory.StartNew(() => SaveMatch(game, started, ended, with, computer), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (!IsDisposed) RefreshReview();
        }
        catch (Exception ex) { LogUnexpected(ex); }
    }

    private static void SaveMatch(string game, DateTime started, FrameLog frames, Dictionary<string, object> with, MatchMachine computer)
    {
        // First of all: every moment later adds work that was not there during the match.
        var load = computer == null ? null : computer.Background();
        string log = MatchResources.FindLog(game, started);
        if (log == null) return;
        var match = MatchLogs.Of(game, Path.GetDirectoryName(log));
        var report = match == null ? null : MatchReports.Build(match, frames);
        if (report == null) return;
        ReadDriver(game, with);
        with["quality"] = MatchMachine.Quality(game);
        report.on = with;
        report.filter = MatchMachine.Filter(MatchMachine.OverlayLog, started, DateTime.Now);
        if (computer != null)
        {
            report.load = load;
            // The same zero as the curve: two seconds after the loading screen.
            DateTime zero = (match.LogStart ?? match.Start).AddSeconds((match.PlayFrom ?? 0) + MatchReports.Settle);
            if (report.source == "frames") report.samples = MatchReports.EncodeSamples(computer.Activity(zero, report.length, report.away));
            report.clock = computer.Clock.Select(c => new[] { Math.Round((c.Key - zero).TotalSeconds), c.Value }).Where(c => c[0] > 0 && c[0] <= report.length).ToList();
        }
        MatchReports.Save(DataDir, report);
    }

    private static void SaveMatch(string game, DateTime started, FrameRecorder ended, Dictionary<string, object> with, MatchMachine computer)
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        FrameLog frames = null;
        if (ended != null)
        {
            with["presentChecks"] = ended.Presenter.Confirmations;
            with["fullScans"] = ended.Presenter.FullScans;
            with["maskConflicts"] = ended.Presenter.Conflicts;
            with["lastConfirmedCpu"] = ended.Presenter.LastConfirmedCpu;
            using (ended) frames = ended.Stop();
        }
        using (computer) SaveMatch(game, started, frames, with, computer);
    }

    // The driver's frame limit and low latency mode belong to the conditions of a match as well.
    private static void ReadDriver(string game, Dictionary<string, object> with)
    {
        try
        {
            using (var nv = new NvidiaProfiles())
            {
                string driver = nv.DriverVersion();
                if (driver != null) with["driver"] = driver;
                var profile = nv.Read(GameExe(game));
                if (profile == null) return;
                with["cap"] = profile.Value;
                if (NvidiaProfiles.SeesInternal)
                {
                    int[] raw = LatencyIds.Select(id => nv.ReadValue(profile, id)).Select(v => v.Origin < 0 ? -1 : v.Effective).ToArray();
                    with["latency"] = LatencyMode(raw[0], raw[1], raw[2]);
                }
            }
        }
        // No NVIDIA driver, or one that answers differently.
        catch (Exception) { }
    }

    private void StopFollowing()
    {
        if (recorder != null) recorder.Dispose();
        recorder = null;
        if (machine != null) machine.Dispose();
        machine = null;
        followed = "";
    }

    private async void PostReport(string id)
    {
        if (!webReady || !Regex.IsMatch(id, @"^\d{4}-\d\d-\d\dT\d\d-\d\d-\d\d$")) return;
        string game = directory.Text;
        var m = Msg("report");
        m["id"] = id;
        try
        {
            m["report"] = await Task.Run(() =>
            {
                var match = MatchLogs.Of(game, Path.Combine(GameResources.Find(game, @"Logs\GameLogs"), id));
                return match == null ? null : MatchReports.Of(DataDir, match);
            });
            Post(m);
        }
        catch (Exception ex) { WebLog.Add("report: " + ex.Message); }
    }

    // What the list of matches shows: the numbers, and the curve in a few points.
    private static void Describe(Dictionary<string, object> row, MatchReport r, double? usual)
    {
        row["source"] = r.source; row["fps"] = r.avg; row["low1"] = r.low1; row["lowest"] = r.lowest; row["length"] = r.length; row["usual"] = usual; row["late"] = r.late; row["replay"] = r.replay;
        int part = Math.Max(1, (int)Math.Ceiling(r.fps.Count / 48.0));
        row["spark"] = Enumerable.Range(0, (r.fps.Count + part - 1) / part).Select(i => r.fps.Skip(i * part).Take(part).Average()).Select(v => v == null ? (double?)null : Math.Round(v.Value)).ToList();
    }
}
