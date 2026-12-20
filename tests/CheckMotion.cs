using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;

namespace HotBay
{
    static class CheckMotion
    {
        static void Require(bool ok, string reason)
        {
            if (!ok) throw new Exception(reason);
        }

        static void Main()
        {
            var random = new Random(16);
            Rectangle bounds = new Rectangle(-1920, 36, 1920, 996);
            for (int i = 0; i < 16000; ++i)
            {
                ActionKind action = (ActionKind)(i % 8 + 1);
                Point origin = new Point(random.Next(-1920, 0), random.Next(36, 1032));
                Motion m = new Motion(action, Stage.Menu, bounds, origin, 0, random, true);
                Require(m.Advance(0) == origin && !m.Ready(0), "origin");
                Require(!m.Matches(ActionKind.None, Stage.Menu, bounds) &&
                    !m.Matches(action, Stage.Unknown, bounds) &&
                    !m.Matches(action, Stage.Menu, Rectangle.Empty), "stale target");
                for (int tick = 0; tick < 1100; tick += 15)
                {
                    Point p = m.Advance(tick);
                    Require(bounds.Contains(p), "outside");
                    if (m.Ready(tick)) {
                        Require(p == m.Target && !m.Expired(tick) &&
                            tick >= m.Reaction + m.Travel + m.Settle, "early click");
                        break;
                    }
                }
                Require(m.Ready(1100) && m.Expired(2000) && m.Hold >= 58 && m.Hold <= 125, "timeout");
                var fixedPlan = new Motion(action, Stage.Menu, bounds, origin, 0, random, false);
                Require(fixedPlan.Advance(0) == fixedPlan.Target && !fixedPlan.Ready(74) &&
                    fixedPlan.Ready(75) && fixedPlan.Hold == 90, "fixed mode");
            }
            Console.WriteLine("16000 trajectories and fixed controls passed.");
            string[] files = Directory.GetFiles("work", "verify-*.jpg");
            Array.Sort(files, StringComparer.Ordinal);
            Vision vision = new Vision(typeof(Motion).Assembly.GetManifestResourceStream("HotBay.Cues"));
            using (var frame = new Frame())
            {
                Flow flow = new Flow();
                int previous = -1, nitro = 0;
                Motion plan = null;
                Point cursor = new Point(-980, 455);
                var actions = new List<ActionKind>();
                // One clear menu sample precedes the recording's caption-covered opening.
                for (int t = 0; t < 1500 + files.Length * 500; t += 15)
                {
                    if (plan != null)
                    {
                        cursor = plan.Advance(t);
                        if (!plan.Ready(t)) continue;
                    }
                    int index = t < 1500 ? 286 : (t - 1500) / 500;
                    if (previous != index)
                    {
                        using (Image image = Image.FromFile(files[index])) frame.Read(image, true);
                        vision.SetFrame(frame);
                        previous = index;
                    }
                    ActionKind action = flow.Evaluate(vision, t * .001, true);
                    if (plan != null)
                    {
                        if (plan.Matches(action, flow.Stage, bounds))
                        {
                            t += plan.Hold;
                            flow.Applied(action, t * .001);
                            if (action == ActionKind.Nitro) nitro++;
                            else actions.Add(action);
                        }
                        else { Console.WriteLine("Cancelled {0} at {1}", plan.Action, t); flow.Interrupted(); }
                        plan = null;
                    }
                    else if (action != ActionKind.None)
                    {
                        plan = new Motion(action, flow.Stage, bounds, cursor, t, random, true);
                        continue;
                    }
                    t += 155;
                }
                string trace = string.Join(",", actions);
                Console.WriteLine("{0} samples, {1}, nitro={2}, laps={3}", files.Length, trace, nitro, flow.Laps);
                Require(trace == "Open,Match,Throttle,Confirm,Return,Open,Match" && nitro > 0 && flow.Laps == 1, "motion replay");
            }
        }
    }
}
