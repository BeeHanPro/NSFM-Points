using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;

namespace HotBay
{
    class RecoveryTest
    {
        static void Check(bool ok, string note) { if (!ok) throw new Exception(note); }
        [STAThread]
        static void Main()
        {
            try { Run(); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); Environment.ExitCode = 1; }
        }
        static void Run()
        {
            bool changed;
            var watch = new Watch();
            Check(!watch.Check(Stage.Unknown, 0, out changed) && changed, "watch start");
            Check(!watch.Check(Stage.Unknown, 29, out changed) && !changed, "early watch");
            Check(watch.Check(Stage.Unknown, 30, out changed), "unknown watch");
            Check(!watch.Check(Stage.Unknown, 31, out changed), "watch spam");
            Check(!watch.Check(Stage.Reward, 32, out changed) && changed, "watch reward");
            Check(watch.Check(Stage.Reward, 62, out changed), "watch timeout");
            Check(GameWindow.CompareCursor(Point.Empty, new Point(0,2))==ClickResult.Pending, "normal");
            Check(GameWindow.CompareCursor(Point.Empty, new Point(-3,10))==ClickResult.Drift, "small drift");
            Check(GameWindow.CompareCursor(Point.Empty, new Point(11,0))==ClickResult.Interrupted, "user takeover");
            Console.WriteLine("PASS watchdog and drift");
            var vision = new Vision(typeof(Flow).Assembly.GetManifestResourceStream("HotBay.Cues"));
            using (var frame = new Frame())
            {
                Action<string> show = delegate(string name) {
                    using (Image image = Image.FromFile(Path.Combine("work",name+".png"))) frame.Read(image, false);
                    vision.SetFrame(frame);
                };
                foreach (var kind in new[]{ActionKind.Return, ActionKind.Confirm, ActionKind.Open, ActionKind.Match})
                {
                    string file = kind == ActionKind.Return ? "ref-12" : kind == ActionKind.Confirm ? "ref-11" :
                                  kind == ActionKind.Open ? "menu" : "ref-02";
                    show(file);
                    var flow = new Flow();
                    Func<double, ActionKind> at = t => flow.Evaluate(vision, t, true);
                    Check(at(0)==ActionKind.None && at(.2)==kind, "first "+kind);
                    flow.Applied(kind,.2);
                    double time=.2;
                    foreach (int delay in new[]{3,6,15,30,30})
                    {
                        Check(at(time+delay-.1)==ActionKind.None,"early "+kind);
                        time+=delay+.01;
                        Check(at(time)==ActionKind.None && at(time+.2)==kind,"retry failed "+kind+" delay="+delay);
                        time+=.2;
                        flow.Applied(kind,time);
                    }
                    Check(flow.Laps==0,"count before return");
                    flow.Interrupted();
                    Array.Clear(frame.Pixels,0,frame.Pixels.Length);
                    vision.SetFrame(frame);
                    for(int i=0;i<90;i++) Check(at(100+i)==ActionKind.None,"blind click");
                    show(file);
                    Check(at(1500)==ActionKind.None && at(1500.2)==kind,"resume");
                    if (kind==ActionKind.Return)
                    {
                        show("menu");
                        at(1501); at(1501.2); at(1502);
                        Check(flow.Laps==1,"count after return");
                        TestStop(flow);
                    }
                    Console.WriteLine("PASS "+kind+" retries, unknown, resume, count");
                }
            }
        }

        static void TestStop(Flow flow)
        {
            var output = new RunLog(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-logs"));
            using (var panel = new ControlPanel(output))
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Type type = typeof(ControlPanel);
                type.GetField("flow",flags).SetValue(panel,flow);
                var runtime = (Stopwatch)type.GetField("runtime",flags).GetValue(panel);
                runtime.Start();
                System.Threading.Thread.Sleep(1050);
                type.GetMethod("StopRun",flags).Invoke(panel,new object[]{"测试停止"});
                string stats = ((Label)type.GetField("stats",flags).GetValue(panel)).Text;
                Check(stats.Contains("已完成 1 轮") && !stats.Contains("00:00:00") && !runtime.IsRunning, "stats");
                Check((int)type.GetProperty("Laps",flags).GetValue(panel,null)==1, "stopped count");
                Check(!panel.IsHandleCreated,"unexpected native handle");
                string log = File.ReadAllText(output.FileName);
                Check(log.Contains("测试停止") && log.Contains(stats) && log.Contains("1.7"),"log content");
                var invalid = new RunLog(output.FileName);
                invalid.Write("invalid directory");
                Check(invalid.Error!=null,"unwritable log");
                Console.WriteLine("PASS stopped time and laps, persisted UTF8 log, I/O failure");
            }
        }
    }
}
