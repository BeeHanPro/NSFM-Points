using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace HotBay
{
    static class Verify
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        private sealed class Sample
        {
            public Cue Cue;
            public string File;
            public Rectangle Box;
            public Sample(Cue cue, string file, int x, int y, int w, int h)
            {
                Cue = cue; File = file; Box = new Rectangle(x, y, w, h);
            }
        }

        private static readonly Sample[] Samples = {
            new Sample(Cue.Menu, "menu.png", 16, 26, 111, 22),
            new Sample(Cue.Tile, "menu.png", 719, 284, 114, 21),
            new Sample(Cue.Panel, "ref-02.png", 781, 23, 142, 20),
            new Sample(Cue.Match, "ref-02.png", 838, 480, 60, 20),
            new Sample(Cue.Ready, "ref-05.png", 773, 377, 36, 52),
            new Sample(Cue.Race, "ref-08.png", 413, 31, 60, 21),
            new Sample(Cue.Reset, "ref-08.png", 12, 316, 20, 22),
            new Sample(Cue.Reset, "ref-09.png", 12, 316, 20, 22),
            new Sample(Cue.Nitro, "ref-05.png", 826, 326, 38, 48),
            new Sample(Cue.Nitro, "ref-07.png", 826, 326, 38, 48),
            new Sample(Cue.Finish, "ref-10.png", 380, 113, 204, 56),
            new Sample(Cue.Ranking, "ref-11.png", 70, 83, 84, 27),
            new Sample(Cue.Confirm, "ref-11.png", 829, 471, 109, 28),
            new Sample(Cue.Reward, "ref-12.png", 415, 41, 131, 28),
            new Sample(Cue.Return, "ref-12.png", 408, 492, 173, 15),
            new Sample(Cue.Queue, "ref-03.png", 437, 27, 86, 17),
            new Sample(Cue.ZeroSpeed, "ref-05.png", 451, 476, 55, 21),
            new Sample(Cue.ZeroSpeed, "ref-06.png", 451, 476, 55, 21),
            new Sample(Cue.Leisure, "ref-03.png", 702, 478, 77, 19)
        };

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 0) return 2;
            if (args[0] == "learn") { Learn(); return 0; }
            if (args[0] == "replay") return Replay();
            if (args[0] == "observe")
            {
                try { ObserveScreenFlow(); return 0; }
                catch (InvalidOperationException ex) { Console.Error.WriteLine(ex.Message); return 18; }
            }
            if ((args[0] == "image" || args[0] == "resume-race" || args[0] == "resume-menu") && args.Length == 2)
            {
                using (Bitmap image = new Bitmap(args[1]))
                using (Bitmap content = image.Clone(GameWindow.ContentBounds(new Rectangle(Point.Empty, image.Size)), image.PixelFormat))
                using (Frame frame = new Frame())
                {
                    Vision vision = new Vision(File.OpenRead("work/cues.bin"));
                    frame.Read(content, true);
                    vision.SetFrame(frame);
                    foreach (Cue cue in Enum.GetValues(typeof(Cue))) Console.WriteLine("{0} {1:0.000}", cue, vision.Score(cue));
                    if (args[0] == "resume-race")
                    {
                        Flow flow = new Flow();
                        flow.Applied(ActionKind.Open, 0);
                        flow.Interrupted();
                        if (flow.Evaluate(vision, 5, false) != ActionKind.None) return 11;
                        if (flow.Evaluate(vision, 5.17, false) != ActionKind.Throttle || flow.Stage != Stage.Racing) return 12;
                        flow.Applied(ActionKind.Throttle, 5.17);
                        flow.Interrupted();
                        for (int i = 0; i < 5; i++)
                            if (flow.Evaluate(vision, 6 + i * .17, false) != ActionKind.None) return 14;
                        Console.WriteLine("Reattached directly to the live race frame and selected throttle once.");
                    }
                    if (args[0] == "resume-menu")
                    {
                        Flow flow = new Flow();
                        flow.Applied(ActionKind.Match, 0);
                        flow.Interrupted();
                        if (flow.Evaluate(vision, 5, false) != ActionKind.None) return 15;
                        if (flow.Evaluate(vision, 5.17, false) != ActionKind.Open || flow.Stage != Stage.Menu) return 16;
                        Console.WriteLine("After a focus interruption, the current live menu returned the assistant to the correct opening action.");
                    }
                }
                return 0;
            }
            if (args[0] == "window" && args.Length == 2)
            {
                using (GameWindow game = GameWindow.FromWindow(new IntPtr(long.Parse(args[1]))))
                {
                    if (game == null) return 9;
                    Rectangle content = GameWindow.ContentBounds(new Rectangle(0, 0, 1920, 1032));
                    if (content != new Rectangle(0, 36, 1920, 996)) return 10;
                    Console.WriteLine("The running NFS game window was accepted. Client geometry matches the recorded game area.");
                    return 0;
                }
            }
            if (args[0] == "requires-elevation" && args.Length == 2)
            {
                using (GameWindow game = GameWindow.FromWindow(new IntPtr(long.Parse(args[1]))))
                {
                    if (game == null || !game.RequiresHigherIntegrity) return 19;
                    Console.WriteLine("A standard-user assistant detected the higher-integrity game before sending input.");
                    return 0;
                }
            }
            if (args[0] == "smoke")
            {
                using (ControlPanel panel = new ControlPanel())
                {
                    IntPtr handle = panel.Handle;
                    if (handle == IntPtr.Zero) throw new InvalidOperationException("The control window was not created.");
                    SendMessage(handle, 0x0312, new IntPtr(1), IntPtr.Zero);
                    if (!panel.Controls[1].Text.Contains("已收到 F8")) throw new InvalidOperationException("F8 did not arm the assistant.");
                    SendMessage(handle, 0x0312, new IntPtr(2), IntPtr.Zero);
                    if (!panel.Controls[1].Text.Contains("已停止")) throw new InvalidOperationException("F10 did not stop the assistant.");
                    panel.Close();
                }
                using (Frame frame = new Frame())
                using (Form other = new Form { Text = "验证窗口" })
                {
                    var constructor = typeof(GameWindow).GetConstructor(
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                        null, new[] { typeof(IntPtr), typeof(int) }, null);
                    using (GameWindow notForeground = (GameWindow)constructor.Invoke(new object[] { other.Handle, System.Diagnostics.Process.GetCurrentProcess().Id }))
                    {
                        if (notForeground.Capture(frame) || notForeground.Move(new Motion(ActionKind.Open, Stage.Menu, Frame.Client, Point.Empty, 0, new Random(1), true), 50) != ClickResult.TargetUnavailable)
                            throw new InvalidOperationException("A background window accepted capture or click.");
                    }
                }
                Console.WriteLine("The control window initialized successfully.");
                Console.WriteLine("F8 armed the assistant and F10 stopped it before any capture or click.");
                Console.WriteLine("Capture and clicks were rejected for a background window.");
                return 0;
            }
            return 2;
        }

        private static void Learn()
        {
            using (BinaryWriter writer = new BinaryWriter(File.Create("work/cues.bin")))
            using (Frame frame = new Frame())
            {
                writer.Write(Samples.Length);
                foreach (Sample sample in Samples)
                {
                    using (Image image = Image.FromFile(Path.Combine("work", sample.File))) frame.Read(image, false);
                    writer.Write((byte)sample.Cue);
                    Fingerprint.Learn(frame, sample.Box).Write(writer);
                }
            }
        }

        private static int Replay()
        {
            Stall stall = new Stall();
            int[] still = new int[336];
            int[] moving = new int[336];
            for (int i = 0; i < moving.Length; i++) moving[i] = 20;
            if (stall.Update(still, 0) || stall.Update(still, 2.49) || !stall.Update(still, 2.5)) return 3;
            stall.MarkSent();
            if (stall.Update(still, 4) || stall.Update(moving, 4.1) || !stall.Update(moving, 6.7)) return 4;
            Console.WriteLine("Stall check passed at 2.50 s, one reset per stall, rearmed after motion.");

            List<ActionKind> required = new List<ActionKind>();
            List<ActionKind> nitro = new List<ActionKind>();
            Flow flow = new Flow();
            Vision vision = new Vision(File.OpenRead("work/cues.bin"));
            string[] files = Directory.GetFiles("work", "verify-*.jpg");
            Array.Sort(files, StringComparer.Ordinal);
            using (Frame frame = new Frame())
            {
                using (Image opening = Image.FromFile(files[286])) frame.Read(opening, true);
                vision.SetFrame(frame);
                // The video opens with a caption covering the tile. Use the uncaptioned return to check opening from the same menu.
                if (flow.Evaluate(vision, -.34, true) != ActionKind.None || flow.Evaluate(vision, -.17, true) != ActionKind.Open) return 5;
                flow.Applied(ActionKind.Open, -.17);
                required.Add(ActionKind.Open);
                for (int i = 0; i < files.Length; i++)
                {
                    using (Image input = Image.FromFile(files[i])) frame.Read(input, true);
                    vision.SetFrame(frame);
                    double now = i / 2.0;
                    ActionKind action = flow.Evaluate(vision, now, true);
                    if (action != ActionKind.None)
                    {
                        Console.WriteLine("{0,5:0.0} {1}", now, action);
                        if (action == ActionKind.Nitro) nitro.Add(action);
                        else required.Add(action);
                        flow.Applied(action, now);
                    }
                }

                using (Image stopped = Image.FromFile(files[125])) frame.Read(stopped, true);
                vision.SetFrame(frame);
                Flow stationary = new Flow();
                stationary.Applied(ActionKind.Throttle, 0);
                int resets = 0;
                for (int i = 0; i < 40; i++)
                {
                    double time = i * .17;
                    if (stationary.Evaluate(vision, time, false) == ActionKind.Reset)
                    {
                        if (time < 2.5 || time > 3) return 6;
                        stationary.Applied(ActionKind.Reset, time);
                        resets++;
                    }
                }
                if (resets != 1) return 7;
                stationary.Interrupted();
                for (int i = 0; i < 40; i++)
                    if (stationary.Evaluate(vision, 10 + i * .17, false) != ActionKind.None)
                        throw new InvalidOperationException("The same stall triggered another reset after an interruption.");
                Console.WriteLine("Integrated stall replay selected one reset from the frozen race frame.");
            }
            string result = string.Join(",", required.ConvertAll(action => action.ToString()).ToArray());
            Console.WriteLine(result);
            return result == "Open,Match,Throttle,Confirm,Return,Open,Match" && flow.Laps == 1 && nitro.Count > 0 ? 0 : 8;
        }

        private static void ObserveScreenFlow()
        {
            Flow flow = new Flow();
            Vision vision = new Vision(File.OpenRead("work/cues.bin"));
            using (Frame frame = new Frame())
            {
                ReadReference(frame, "menu.png");
                vision.SetFrame(frame);
                ExpectScreen(flow, vision, 0, Stage.Menu, ActionKind.Open);
                flow.Applied(ActionKind.Open, .17);
                ExpectScreen(flow, vision, 1, Stage.Menu, ActionKind.None);

                Array.Clear(frame.Pixels, 0, frame.Pixels.Length);
                vision.SetFrame(frame);
                for (int i = 0; i <= 200; i++)
                    if (flow.Evaluate(vision, 2 + i, true) != ActionKind.None || flow.Stage != Stage.Unknown)
                        throw new InvalidOperationException("An unrecognized screen triggered an action.");

                ReadReference(frame, "ref-02.png");
                for (int y = 481; y < 497; y++)
                    Array.Clear(frame.Pixels, (y * Frame.Width + 794) * 4, 29 * 4);
                vision.SetFrame(frame);
                if (!vision.Has(Cue.Match, .71) || vision.MatchEnabled)
                    throw new InvalidOperationException("The disabled-button fixture has the wrong cues.");
                ExpectScreen(flow, vision, 203, Stage.Panel, ActionKind.None);

                ReadReference(frame, "ref-02.png");
                vision.SetFrame(frame);
                ExpectScreen(flow, vision, 204, Stage.Panel, ActionKind.Match);
                flow.Applied(ActionKind.Match, 204.17);
                ExpectScreen(flow, vision, 205, Stage.Panel, ActionKind.None);

                ReadReference(frame, "ref-03.png");
                vision.SetFrame(frame);
                ExpectScreen(flow, vision, 208, Stage.Waiting, ActionKind.None);

                ReadReference(frame, "ref-12.png");
                vision.SetFrame(frame);
                ExpectScreen(flow, vision, 209, Stage.Reward, ActionKind.Return);
                flow.Applied(ActionKind.Return, 209.17);
                ExpectScreen(flow, vision, 210, Stage.Reward, ActionKind.None);
                if (flow.Laps != 0) throw new InvalidOperationException("A click was counted as a completed lap.");

                ReadReference(frame, "menu.png");
                vision.SetFrame(frame);
                ExpectScreen(flow, vision, 211, Stage.Menu, ActionKind.Open);
                if (flow.Laps != 1) throw new InvalidOperationException("The return to the menu was not counted.");
            }
            Console.WriteLine("Verified screen-first decisions, disabled match, indefinite unknown wait, queue, and confirmed return.");
        }

        private static void ReadReference(Frame frame, string file)
        {
            using (Image image = Image.FromFile(Path.Combine("work", file))) frame.Read(image, false);
        }

        private static void ExpectScreen(Flow flow, Vision vision, double start, Stage stage, ActionKind action)
        {
            ActionKind first = flow.Evaluate(vision, start, false);
            ActionKind second = flow.Evaluate(vision, start + .17, false);
            if (first != ActionKind.None || second != action || flow.Stage != stage)
                throw new InvalidOperationException(string.Format("Expected {0}/{1}, got {2}/{3}/{4}.", stage, action, flow.Stage, first, second));
        }
    }
}

