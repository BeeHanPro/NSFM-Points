using System;
using System.Drawing;

namespace HotBay
{
    // Coordinates are defined on the same 960 x 540 reference as the visual cues.
    sealed class Motion
    {
        private static readonly Point[] Centers = {
            Point.Empty, new Point(800, 257), new Point(871, 491), new Point(790, 405),
            new Point(847, 349), new Point(22, 327), new Point(884, 485), new Point(484, 494),
            new Point(740, 487)
        };
        private static readonly Point[] Radii = {
            Point.Empty, new Point(8, 5), new Point(9, 4), new Point(4, 5),
            new Point(4, 5), new Point(2, 2), new Point(10, 4), new Point(14, 2),
            new Point(6, 3)
        };
        public readonly ActionKind Action;
        public readonly Stage Stage;
        public readonly Rectangle Bounds;
        public readonly Point Start, Target;
        public readonly int Reaction, Travel, Settle, Hold;
        private readonly double bend;
        private readonly long started;
        private long arrived = -1;
        public Point Expected { get; private set; }

        private static int Sample(Random random, int min, int max)
        {
            return min + (int)Math.Round((random.NextDouble() + random.NextDouble()) * .5 * (max - min));
        }

        public Motion(ActionKind action, Stage stage, Rectangle bounds, Point start,
                      long now, Random random, bool smooth)
        {
            Action = action;
            Stage = stage;
            Bounds = bounds;
            Start = Expected = start;
            started = now;
            Point p = Centers[(int)action], r = Radii[(int)action];
            if (smooth) p.Offset(Sample(random, -r.X, r.X), Sample(random, -r.Y, r.Y));
            Target = new Point(bounds.Left + (int)Math.Round(p.X * (double)bounds.Width / Frame.Client.Width),
                bounds.Top + (int)Math.Round((p.Y - Frame.Client.Y) * (double)bounds.Height / Frame.Client.Height));
            if (!smooth) { Settle = 75; Hold = 90; return; }
            bool urgent = action == ActionKind.Throttle || action == ActionKind.Nitro || action == ActionKind.Reset;
            Reaction = urgent ? Sample(random, 10, 60) : Sample(random, 65, 270);
            Settle = urgent ? Sample(random, 20, 45) : Sample(random, 35, 95);
            Hold = Sample(random, 58, 125);
            double dx = Target.X - (double)start.X, dy = Target.Y - (double)start.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy) / bounds.Width;
            double scale = Math.Min(1, Math.Sqrt(distance));
            Travel = distance < .004 ? 0 : (int)(Sample(random, 55, 95) +
                scale * (urgent ? Sample(random, 90, 165) : Sample(random, 190, 350)));
            bend = (random.NextDouble() - .5) * .14;
        }

        public bool Matches(ActionKind action, Stage stage, Rectangle bounds)
        {
            return action == Action && stage == Stage && bounds == Bounds;
        }

        // Use elapsed time so a delayed UI tick does not queue obsolete moves.
        public Point Advance(long now)
        {
            long elapsed = now - started - Reaction;
            if (elapsed < 0) return Start;
            if (elapsed >= Travel)
            {
                if (arrived < 0) arrived = now;
                return Expected = Target;
            }
            double t = (double)elapsed / Travel;
            double u = t * t * (3 - 2 * t);
            double v = 4 * u * (1 - u) * bend;
            double dx = Target.X - Start.X, dy = Target.Y - Start.Y;
            int x = (int)Math.Round(Start.X + dx * u - dy * v);
            int y = (int)Math.Round(Start.Y + dy * u + dx * v);
            return Expected = new Point(
                Math.Max(Math.Min(Start.X, Bounds.Left), Math.Min(Math.Max(Start.X, Bounds.Right - 1), x)),
                Math.Max(Math.Min(Start.Y, Bounds.Top), Math.Min(Math.Max(Start.Y, Bounds.Bottom - 1), y)));
        }

        public bool Ready(long now) { return arrived >= 0 && now - arrived >= Settle; }
        public bool Expired(long now) { return now - started > Reaction + Travel + Settle + 500; }
    }
}
