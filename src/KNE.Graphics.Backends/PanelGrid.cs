// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Graphics.Backends;

// Coverage is independent of Skia and of device lifetime.
internal static class PanelGrid
{
    internal static (byte[] Ring, byte[] Fill) Rasterize(
        double x0, double y0, double x1, double y1, double radius, double thickness, int side, double? innerRadius = null)
    {
        var ring = new byte[side*side];
        var fill = new byte[side*side];
        // Rasterize the two contours independently. The interior covers
        // exactly the samples excluded from the ring, even on a diagonal.
        Add(ring,radius);
        Add(fill,radius-thickness);
        for (int i=0;i<ring.Length;i++) ring[i]=(byte)Math.Max(0,ring[i]-fill[i]);
        // Layout rounding changes the pen width, while WPF computes the
        // background radius from the original (unrounded) border property.
        if (innerRadius is { } inner && inner != radius - thickness)
        {
            Array.Clear(fill);
            Add(fill,inner,thickness+inner);
        }
        return (ring,fill);

        void Add(byte[] counts, double r, double? center = null)
        {
            int n = Steps(r);
            double inset = center ?? radius;
            double top = y0+inset, bottom = y1-inset;
            var left = new double[n+1];
            var right = new double[n+1];
            var upper = new double[n+1];
            var lower = new double[n+1];
            int count = 0;
            for (int step=0;step<=n;step++)
            {
                double t = (double)step/n;
                // At the diagonal the maximum axis curvature drops.
                // Join adjacent half-steps only when both endpoint
                // second differences fit the same quarter-pixel bound.
                if ((step & 1) != 0)
                {
                    double u = Math.Min(step-1,n-step-1)/(double)n;
                    if (r*((1-Kappa)*(1-u)+(2*Kappa-1)*u)*4 <= .25*n*n) continue;
                }
                int i = count++;
                left[i] = Arc(x0+inset,-r,t);
                right[i] = Arc(x1-inset,r,t);
                upper[i] = Arc(top,-r,1-t);
                lower[i] = Arc(bottom,r,1-t);
            }
            n = count-1;
            // Half-open spans on the 8 x 8 sample grid. Do not round the
            // intersection before deciding which samples fall inside.
            for (int row=0;row<8*side;row++)
            {
                double y = row/8d;
                if (y < upper[n] || y >= lower[n]) continue;
                int j = 0;
                while (j < n && (y < upper[j] || y >= lower[j])) j++;
                double[] arc = y < top ? upper : lower;
                double u = j == 0 ? 0 : (y-arc[j-1])/(arc[j]-arc[j-1]);
                int Start(double[] xs) => (int)Math.Ceiling(8*(j == 0 ? xs[0] :
                    xs[j-1]+u*(xs[j]-xs[j-1]))-1e-8);
                int first = Start(left), end = Start(right);
                for (int col=first/8;col*8<end;col++)
                {
                    int samples = Math.Min(end,8*col+8)-Math.Max(first,8*col);
                    int index = row/8*side+col;
                    counts[index] = (byte)(counts[index]+samples);
                }
            }
        }
    }

    private const double Kappa = .5522847498307936;
    private static int Steps(double radius)
    {
        // Halving a cubic interval quarters its second difference.
        int steps = 1;
        while (radius*(1-Kappa) > .25*steps*steps) steps *= 2;
        return steps;
    }

    private static double Arc(double center, double radius, double t)
    {
        static double Grid(double x) => Math.Floor(x*16+.5)/16;
        double Point(double f) => Grid(center+radius*f);
        double u = 1-t;
        return Grid(u*u*(1+2*t)*Point(1)+3*u*t*t*Point(Kappa)+t*t*t*Point(0));
    }
}
