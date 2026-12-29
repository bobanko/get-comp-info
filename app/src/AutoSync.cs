using System;
using System.Net.NetworkInformation;

namespace CompInfo
{
    // When the program synchronizes by itself (the timer and the triggers are AutoSync of app\wpf). Only the times:
    // the earliest request wins, a request made while a synchronization runs is kept for the next one.
    public class AutoSyncSchedule
    {
        // Seconds. Start: at once, so the colleagues' version of the record of this computer comes before the new collection.
        public const int AfterStart = 1, AfterChange = 10, AfterNetwork = 5, Period = 15 * 60;
        // A section that works with the data of the colleagues (free addresses) is opened: not more often than this.
        public const int FreshEnough = 5 * 60;
        // After a failure or without internet the pauses grow.
        static readonly int[] Pauses = { 60, 2 * 60, 5 * 60, Period };

        readonly object gate = new object();
        DateTime due = DateTime.MaxValue, succeeded = DateTime.MinValue;
        int failures;

        public void Request(DateTime now, int seconds)
        {
            lock (gate) Ask(now, seconds);
        }

        void Ask(DateTime now, int seconds)
        {
            DateTime at = now.AddSeconds(seconds);
            if (at < due) due = at;
        }

        // The network appeared or changed: what failed before may work now.
        public void NetworkChanged(DateTime now)
        {
            lock (gate) { failures = 0; Ask(now, AfterNetwork); }
        }

        public void DataNeeded(DateTime now)
        {
            lock (gate) if (now < succeeded || (now - succeeded).TotalSeconds > FreshEnough) Ask(now, 0);
        }

        public bool Due(DateTime now)
        {
            lock (gate)
            {
                // the clock of the computer was set back
                if (due != DateTime.MaxValue && (due - now).TotalSeconds > Period) due = now.AddSeconds(Period);
                return now >= due;
            }
        }

        public void Started()
        {
            lock (gate) due = DateTime.MaxValue;
        }

        public void Finished(DateTime now, bool success)
        {
            lock (gate)
            {
                if (success) { failures = 0; succeeded = now; Ask(now, Period); return; }
                Ask(now, Pauses[Math.Min(failures, Pauses.Length - 1)]);
                failures++;
            }
        }
    }

    // The automatic synchronization asks nothing: what needs a decision waits for «Синхронизировать».
    public class SilentQuestions : ISyncQuestions
    {
        public void Progress(string text) { }

        public string ResolveConflict(string title, JsonObject local, JsonObject cloud, bool cloudNewer, out JsonObject result)
        {
            result = null;
            return "defer";
        }

        public int DeletedInCloud(string title, string details, bool deletionNewer) { return 2; }
        public int SameComputer(string title, string details) { return 2; }
    }

    public static class Internet
    {
        public static readonly string[] Hosts = { "8.8.8.8", "1.1.1.1" };

        // One of the hosts answers a ping (up to 2 seconds each).
        public static bool Available()
        {
            if (!NetworkInterface.GetIsNetworkAvailable()) return false;
            foreach (string host in Hosts)
            {
                try
                {
                    using (Ping ping = new Ping())
                        if (ping.Send(host, 2000).Status == IPStatus.Success) return true;
                }
                catch (Exception) { }
            }
            return false;
        }
    }
}
