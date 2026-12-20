using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace HotBay
{
    enum Cue { Menu, Tile, Panel, Match, Ready, Race, Reset, Nitro, Finish, Ranking, Confirm, Reward, Return, Queue, ZeroSpeed, Leisure }
    enum ActionKind { None, Open, Match, Throttle, Nitro, Reset, Confirm, Return, Requeue }
    enum Stage { Unknown, Menu, Panel, Waiting, Ready, Racing, Settling, Reward, Lobby }

    sealed class Frame : IDisposable
    {
        public const int Width = 960;
        public const int Height = 540;
        public static readonly Rectangle Client = new Rectangle(0, 18, 960, 498);
        private readonly Bitmap normal = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        internal readonly byte[] Pixels = new byte[Width * Height * 4];

        public void Read(Image input, bool clientOnly)
        {
            using (Graphics graphics = Graphics.FromImage(normal))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                graphics.DrawImage(input, clientOnly ? Client : new Rectangle(0, 0, Width, Height),
                    0, 0, input.Width, input.Height, GraphicsUnit.Pixel);
            }
            BitmapData data = normal.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, Pixels, 0, Pixels.Length); }
            finally { normal.UnlockBits(data); }
        }

        public int Gray(int x, int y)
        {
            int p = (y * Width + x) * 4;
            return (Pixels[p] * 29 + Pixels[p + 1] * 150 + Pixels[p + 2] * 77) >> 8;
        }

        public double Mean(Rectangle box)
        {
            int sum = 0;
            int count = 0;
            for (int y = box.Top; y < box.Bottom; y += 3)
                for (int x = box.Left; x < box.Right; x += 3)
                {
                    sum += Gray(x, y);
                    count++;
                }
            return (double)sum / count;
        }

        public int[] Scene()
        {
            const int columns = 24;
            const int rows = 14;
            int[] scene = new int[columns * rows];
            for (int i = 0; i < scene.Length; i++)
            {
                int x = 179 + (i % columns) * 25;
                int y = 173 + (i / columns) * 19;
                scene[i] = (int)Mean(new Rectangle(x, y, 18, 15));
            }
            return scene;
        }

        public void Dispose() { normal.Dispose(); }
    }

    sealed class Fingerprint
    {
        private static readonly Point[] Offsets = {
            new Point(0, 0), new Point(0, -1), new Point(0, 1), new Point(-1, 0), new Point(1, 0),
            new Point(-2, -2), new Point(0, -2), new Point(2, -2), new Point(-2, 0), new Point(2, 0),
            new Point(-2, 2), new Point(0, 2), new Point(2, 2)
        };
        private readonly Rectangle box;
        private readonly short[] weights;
        private readonly double magnitude;

        private Fingerprint(Rectangle box, short[] weights)
        {
            this.box = box;
            this.weights = weights;
            long total = 0;
            foreach (int weight in weights) total += weight * weight;
            magnitude = Math.Sqrt(total);
        }

        public static Fingerprint Learn(Frame frame, Rectangle box)
        {
            List<int> samples = new List<int>();
            long sum = 0;
            for (int y = box.Top; y < box.Bottom; y += 2)
                for (int x = box.Left; x < box.Right; x += 2)
                {
                    int value = frame.Gray(x, y);
                    samples.Add(value);
                    sum += value;
                }
            double average = (double)sum / samples.Count;
            short[] weights = new short[samples.Count];
            for (int i = 0; i < weights.Length; i++) weights[i] = (short)Math.Round(4 * (samples[i] - average));
            return new Fingerprint(box, weights);
        }

        public double Score(Frame frame)
        {
            double best = 0;
            foreach (Point offset in Offsets)
            {
                long sum = 0;
                long squares = 0;
                long dot = 0;
                int sample = 0;
                for (int y = box.Top + offset.Y; y < box.Bottom + offset.Y; y += 2)
                    for (int x = box.Left + offset.X; x < box.Right + offset.X; x += 2)
                    {
                        int value = frame.Gray(x, y);
                        sum += value;
                        squares += value * value;
                        dot += value * weights[sample++];
                    }
                double spread = squares - (double)sum * sum / sample;
                if (spread > 49 * sample && magnitude > 0)
                    best = Math.Max(best, dot / (magnitude * Math.Sqrt(spread)));
            }
            return best;
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write(box.X); writer.Write(box.Y); writer.Write(box.Width); writer.Write(box.Height);
            writer.Write(weights.Length);
            foreach (short weight in weights) writer.Write(weight);
        }

        public static Fingerprint Read(BinaryReader reader)
        {
            Rectangle box = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            short[] weights = new short[reader.ReadInt32()];
            for (int i = 0; i < weights.Length; i++) weights[i] = reader.ReadInt16();
            return new Fingerprint(box, weights);
        }
    }

    sealed class Vision
    {
        private readonly Dictionary<Cue, List<Fingerprint>> fingerprints = new Dictionary<Cue, List<Fingerprint>>();
        private readonly Dictionary<Cue, double> scores = new Dictionary<Cue, double>();
        private Frame frame;

        public Vision(Stream stream)
        {
            using (BinaryReader reader = new BinaryReader(stream))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    Cue cue = (Cue)reader.ReadByte();
                    List<Fingerprint> list;
                    if (!fingerprints.TryGetValue(cue, out list)) fingerprints[cue] = list = new List<Fingerprint>();
                    list.Add(Fingerprint.Read(reader));
                }
            }
        }

        public void SetFrame(Frame frame) { this.frame = frame; scores.Clear(); }

        public double Score(Cue cue)
        {
            double score;
            if (scores.TryGetValue(cue, out score)) return score;
            score = 0;
            foreach (Fingerprint sample in fingerprints[cue]) score = Math.Max(score, sample.Score(frame));
            scores[cue] = score;
            return score;
        }

        public bool Has(Cue cue, double minimum) { return Score(cue) >= minimum; }
        public bool MatchEnabled { get { return frame.Mean(new Rectangle(794, 481, 29, 16)) >= 152; } }
        public int[] Scene() { return frame.Scene(); }
    }

    sealed class Stall
    {
        private int[] reference;
        private double? unchangedSince;
        private bool sent;

        public void Clear() { reference = null; unchangedSince = null; sent = false; }
        public void Interrupted() { unchangedSince = null; }

        public bool Update(int[] scene, double now)
        {
            if (reference == null || Changed(reference, scene))
            {
                reference = scene;
                unchangedSince = now;
                sent = false;
            }
            if (!unchangedSince.HasValue) unchangedSince = now;
            return !sent && now - unchangedSince.Value >= 2.5;
        }

        public void MarkSent() { sent = true; }

        private static bool Changed(int[] before, int[] after)
        {
            int differences = 0;
            int total = 0;
            for (int i = 0; i < before.Length; i++)
            {
                int change = Math.Abs(before[i] - after[i]);
                total += change;
                if (change >= 13) differences++;
            }
            return differences * 100 >= before.Length * 12 || total >= before.Length * 6;
        }
    }

    sealed class Flow
    {
        private readonly Stall stall = new Stall();
        private ActionKind candidate;
        private Stage previousObservation;
        private Stage lastKnownStage;
        private double actionAt;
        private double nitroDarkSince = -1;
        private bool nitroSpent;
        private bool throttleApplied;
        private bool returnSent;
        public int Attempts { get; private set; }
        public double RetryAt { get; private set; }
        private double racingSince = -1;
        public Stage Stage { get; private set; }
        public int Laps { get; private set; }
        public const int DefaultTimeout = 120;
        private double? matchSince;
        private double nextRecovery;
        public int Recoveries { get; private set; }
        public bool TrackingMatch { get { return matchSince.HasValue; } }
        public int MatchSeconds(double now) { return (int)Math.Max(0, now - (matchSince ?? now)); }

        public void RestartMatchClock(double now)
        {
            // Ignore time spent paused or outside the foreground game.
            if (TrackingMatch) matchSince = now;
        }

        public void Interrupted()
        {
            candidate = ActionKind.None;
            Stage = previousObservation = Stage.Unknown;
            stall.Interrupted();
            nitroDarkSince = -1;
        }

        public ActionKind Evaluate(Vision vision, double now, bool automaticNitro, int timeout = DefaultTimeout)
        {
            Stage observed = Observe(vision);
            // The queue banner can disappear while the car is still in the lobby.
            if (observed == Stage.Unknown && TrackingMatch && vision.Has(Cue.Leisure, .72))
                observed = Stage.Lobby;
            bool sameStage = observed == previousObservation;
            previousObservation = observed;
            Stage = sameStage ? observed : Stage.Unknown;
            if (Stage != Stage.Unknown && Stage != lastKnownStage) ConfirmStage(Stage);
            if (Stage == Stage.Waiting && !TrackingMatch) matchSince = now;

            if (observed != Stage.Racing)
            {
                stall.Interrupted();
                nitroDarkSince = -1;
            }

            ActionKind intended = Identify(observed, vision, now, automaticNitro, timeout);
            bool sameAction = intended == candidate;
            candidate = intended;
            return sameStage && sameAction ? intended : ActionKind.None;
        }

        private void ConfirmStage(Stage stage)
        {
            lastKnownStage = stage;
            if (stage != Stage.Waiting && stage != Stage.Lobby)
            {
                matchSince = null;
                nextRecovery = 0;
                Recoveries = 0;
            }
            Attempts = 0;
            RetryAt = 0;
            if (stage == Stage.Menu || stage == Stage.Panel)
            {
                if (returnSent) Laps++;
                returnSent = false;
            }
            if (stage == Stage.Menu || stage == Stage.Panel || stage == Stage.Waiting)
            {
                throttleApplied = false;
                racingSince = -1;
                nitroSpent = false;
                nitroDarkSince = -1;
                stall.Clear();
            }
        }

        private static Stage Observe(Vision vision)
        {
            if (vision.Has(Cue.Reward, .72)) return Stage.Reward;
            if (vision.Has(Cue.Ranking, .79) || vision.Has(Cue.Finish, .68)) return Stage.Settling;
            if (vision.Has(Cue.Race, .69)) return Stage.Racing;
            if (vision.Has(Cue.Ready, .72)) return Stage.Ready;
            if (vision.Has(Cue.Panel, .73)) return Stage.Panel;
            if (vision.Has(Cue.Menu, .76) && vision.Has(Cue.Tile, .64)) return Stage.Menu;
            if (vision.Has(Cue.Queue, .82)) return Stage.Waiting;
            return Stage.Unknown;
        }

        private bool CanNavigate(Stage observed, double now)
        {
            return observed != lastKnownStage || Attempts == 0 || now >= RetryAt;
        }

        private ActionKind Identify(Stage observed, Vision vision, double now, bool automaticNitro, int timeout)
        {
            switch (observed)
            {
                case Stage.Menu:
                    if (CanNavigate(observed, now)) return ActionKind.Open;
                    break;

                case Stage.Panel:
                    if (CanNavigate(observed, now) && vision.Has(Cue.Match, .71) && vision.MatchEnabled)
                        return ActionKind.Match;
                    break;

                case Stage.Waiting:
                case Stage.Lobby:
                    if (TrackingMatch && MatchSeconds(now) >= timeout && now >= nextRecovery &&
                        vision.Has(Cue.Leisure, .72)) return ActionKind.Requeue;
                    break;

                case Stage.Ready:
                    if (!throttleApplied && vision.Has(Cue.ZeroSpeed, .80)) return ActionKind.Throttle;
                    break;

                case Stage.Racing:
                    if (racingSince < 0) racingSince = now;
                    if (!throttleApplied && vision.Has(Cue.Ready, .79) && vision.Has(Cue.ZeroSpeed, .80))
                        return ActionKind.Throttle;
                    if (stall.Update(vision.Scene(), now) && vision.Has(Cue.Reset, .52)) return ActionKind.Reset;
                    if (automaticNitro && now - racingSince >= 1.2 && ReadyForNitro(vision.Has(Cue.Nitro, .65), now))
                        return ActionKind.Nitro;
                    break;

                case Stage.Settling:
                    if (CanNavigate(observed, now) && vision.Has(Cue.Ranking, .79) && vision.Has(Cue.Confirm, .70))
                        return ActionKind.Confirm;
                    break;

                case Stage.Reward:
                    if (CanNavigate(observed, now) && vision.Has(Cue.Return, .64)) return ActionKind.Return;
                    break;
            }
            return ActionKind.None;
        }

        private bool ReadyForNitro(bool lit, double now)
        {
            if (lit) { nitroDarkSince = -1; return !nitroSpent; }
            if (nitroDarkSince < 0) nitroDarkSince = now;
            if (now - nitroDarkSince >= .6 && now - actionAt >= 2) nitroSpent = false;
            return false;
        }

        public void Applied(ActionKind action, double now)
        {
            candidate = ActionKind.None;
            actionAt = now;
            switch (action)
            {
                case ActionKind.Open:
                case ActionKind.Match:
                case ActionKind.Confirm:
                case ActionKind.Return:
                    Attempts++;
                    RetryAt = now + (Attempts == 1 ? 3 : Attempts == 2 ? 6 : Attempts == 3 ? 15 : 30);
                    if (action == ActionKind.Return) returnSent = true;
                    if (action == ActionKind.Match) matchSince = now;
                    break;
                case ActionKind.Requeue:
                    Recoveries++;
                    nextRecovery = now + 30;
                    break;
                case ActionKind.Throttle: throttleApplied = true; break;
                case ActionKind.Nitro: nitroSpent = true; break;
                case ActionKind.Reset: stall.MarkSent(); break;
            }
        }
    }
}
