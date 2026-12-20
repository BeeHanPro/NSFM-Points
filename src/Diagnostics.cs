using System;
using System.IO;
using System.Text;

namespace HotBay
{
    sealed class RunLog
    {
        public readonly string Folder;
        public readonly string FileName;
        public string Error { get; private set; }

        public RunLog(string folder)
        {
            Folder = folder;
            FileName = Path.Combine(folder, "HotBay-1.8-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log");
        }

        public void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(FileName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " +
                    message.Replace('\r',' ').Replace('\n',' ') + Environment.NewLine, Encoding.UTF8);
                Error = null;
            }
            catch (Exception e) { Error = e.Message; }
        }
    }

    // A recheck discards stale observations, never the lap or one-shot racing actions.
    sealed class Watch
    {
        private double since, next;
        private Stage current;
        private bool active;
        public void Clear() { active = false; }
        public int Seconds(double now) { return (int)(now - since); }
        public bool Check(Stage stage, double now, out bool changed)
        {
            changed = !active || current != stage;
            if (changed)
            {
                active = true;
                current = stage;
                since = now;
                next = now + (stage == Stage.Racing || stage == Stage.Waiting ? 120 : 30);
            }
            if (now < next) return false;
            next = now + 60;
            return true;
        }
    }
}
