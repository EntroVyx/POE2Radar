namespace POE2Radar.Core.Game;

/// <summary>
/// Where any grid position of the Atlas is in the current view. The game draws the Atlas as a tilted plane, so a node's
/// canvas position is a perspective projection of its grid position. Fitting that projection on the nodes close to the
/// screen gives the place of maps the game has unloaded, and the true direction of maps behind the horizon, whose own
/// canvas position is mirrored or absurdly far away.
/// </summary>
public sealed class AtlasPlane
{
    public readonly record struct Sample(int GridX, int GridY, float X, float Y);

    private const int MinSamples = 12;
    private const double PosUnit = 1000, GridUnit = 10;

    private readonly double[] _h;      // 3x3 without the last entry, which is 1
    private readonly double _gx, _gy;  // grid origin of the fit
    private readonly double _depth;    // depth at the origin's side; the sign tells front from behind

    /// <summary>Samples that agree with the fit, and all samples used.</summary>
    public int Inliers { get; }
    public int Samples { get; }

    private AtlasPlane(double[] h, double gx, double gy, double depth, int inliers, int samples)
        => (_h, _gx, _gy, _depth, Inliers, Samples) = (h, gx, gy, depth, inliers, samples);

    /// <summary>Canvas position of a grid position. <paramref name="direction"/> only: a place behind the horizon has no position,
    /// so a point far out on the correct side is returned instead.</summary>
    public (float X, float Y) Project(int gridX, int gridY, float centerX, float centerY, out bool direction)
    {
        double x = (gridX - _gx) / GridUnit, y = (gridY - _gy) / GridUnit;
        var w = (_h[6] * x + _h[7] * y + 1) * _depth;
        direction = w < 0.05;
        if (!direction) { var (px, py) = Apply(_h, x, y); return ((float)(px * PosUnit), (float)(py * PosUnit)); }
        // Homogeneous direction as seen from the screen's centre; it does not flip when the depth changes sign.
        double cx = centerX / PosUnit, cy = centerY / PosUnit;
        var dx = (_h[0] * x + _h[1] * y + _h[2]) * _depth - w * cx;
        var dy = (_h[3] * x + _h[4] * y + _h[5]) * _depth - w * cy;
        var length = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
        return (centerX + (float)(dx / length * 20000), centerY + (float)(dy / length * 20000));
    }

    /// <summary>Fit on the nodes near the screen. Null when too few of them agree on one projection (a node read mid-pan, a closing Atlas).</summary>
    public static AtlasPlane? Fit(IReadOnlyList<Sample> samples, float tolerance = 40f)
    {
        if (samples.Count < MinSamples) return null;
        double gx = samples.Average(s => (double)s.GridX), gy = samples.Average(s => (double)s.GridY);
        var points = samples.Select(s => (X: (s.GridX - gx) / GridUnit, Y: (s.GridY - gy) / GridUnit, U: s.X / PosUnit, V: s.Y / PosUnit)).ToArray();
        var tol = tolerance / PosUnit;
        bool Agrees(double[] h, (double X, double Y, double U, double V) p)
        {
            var (u, v) = Apply(h, p.X, p.Y);
            return Math.Abs(u - p.U) < tol && Math.Abs(v - p.V) < tol;
        }
        var random = new Random(7);
        double[]? best = null; var bestCount = 0;
        var pick = new (double X, double Y, double U, double V)[4];
        for (var round = 0; round < 250 && bestCount < points.Length * 0.95; round++)
        {
            for (var i = 0; i < 4; i++) pick[i] = points[random.Next(points.Length)];
            if (Solve(pick) is not { } h) continue;
            var count = 0;
            foreach (var p in points) if (Agrees(h, p)) count++;
            if (count > bestCount) (best, bestCount) = (h, count);
        }
        if (best == null) return null;
        for (var pass = 0; pass < 3; pass++)
        {
            var refined = Solve(points.Where(p => Agrees(best, p)).ToArray());
            if (refined == null) break;
            var count = points.Count(p => Agrees(refined, p));
            if (count < bestCount) break;
            (best, bestCount) = (refined, count);
        }
        if (bestCount < MinSamples || bestCount < points.Length * 0.6) return null;
        var inFront = points.Count(p => Agrees(best, p) && best[6] * p.X + best[7] * p.Y + 1 > 0);
        return new AtlasPlane(best, gx, gy, inFront * 2 >= bestCount ? 1 : -1, bestCount, points.Length);
    }

    private static (double U, double V) Apply(double[] h, double x, double y)
    {
        var w = h[6] * x + h[7] * y + 1;
        return ((h[0] * x + h[1] * y + h[2]) / w, (h[3] * x + h[4] * y + h[5]) / w);
    }

    /// <summary>Least squares for the eight unknowns (exact for four points), by Gaussian elimination on the normal equations.</summary>
    private static double[]? Solve(IReadOnlyList<(double X, double Y, double U, double V)> points)
    {
        if (points.Count < 4) return null;
        var m = new double[8, 9];
        Span<double> row = stackalloc double[9];
        foreach (var (x, y, u, v) in points)
            for (var axis = 0; axis < 2; axis++)
            {
                row.Clear();
                var target = axis == 0 ? u : v;
                row[axis * 3] = x; row[axis * 3 + 1] = y; row[axis * 3 + 2] = 1;
                row[6] = -target * x; row[7] = -target * y; row[8] = target;
                for (var i = 0; i < 8; i++) for (var j = 0; j < 9; j++) m[i, j] += row[i] * row[j];
            }
        for (var c = 0; c < 8; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < 8; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
            if (Math.Abs(m[pivot, c]) < 1e-12) return null;
            if (pivot != c) for (var j = c; j < 9; j++) (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
            for (var r = 0; r < 8; r++)
            {
                if (r == c) continue;
                var f = m[r, c] / m[c, c];
                if (f != 0) for (var j = c; j < 9; j++) m[r, j] -= f * m[c, j];
            }
        }
        var h = new double[8];
        for (var i = 0; i < 8; i++) { h[i] = m[i, 8] / m[i, i]; if (!double.IsFinite(h[i])) return null; }
        return h;
    }
}
