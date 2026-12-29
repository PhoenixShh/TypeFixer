namespace TypeFlow.Core;

public enum OcrGrayMode
{
    /// <summary>Standard luma (77/150/29).</summary>
    Luma,
    /// <summary>Darkest channel: coloured ink becomes dark on a light background.</summary>
    MinChannel,
    /// <summary>Brightest channel: light ink on a dark background.</summary>
    MaxChannel
}

/// <summary>
/// Pure grayscale image operations used to prepare screenshots and photos for Tesseract.
/// All methods are deterministic and independent of WPF so they can be unit tested.
/// </summary>
public static class OcrPreprocess
{
    public static byte[] ToGrayscale(byte[] bgra, int width, int height) =>
        ToGrayscale(bgra, width, height, OcrGrayMode.Luma);

    public static byte[] ToGrayscale(byte[] bgra, int width, int height, OcrGrayMode mode)
    {
        if (bgra is null) throw new ArgumentNullException(nameof(bgra));
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4)
            throw new ArgumentException("BGRA buffer is smaller than the image dimensions.");
        var gray = new byte[width * height];
        for (int i = 0, p = 0; i < gray.Length; i++, p += 4)
        {
            // PBGRA32 is premultiplied over transparent: flatten onto white before reading.
            int a = bgra[p + 3];
            int b = Math.Min(255, bgra[p] + (255 - a));
            int g = Math.Min(255, bgra[p + 1] + (255 - a));
            int r = Math.Min(255, bgra[p + 2] + (255 - a));
            gray[i] = mode switch
            {
                OcrGrayMode.MinChannel => (byte)Math.Min(r, Math.Min(g, b)),
                OcrGrayMode.MaxChannel => (byte)Math.Max(r, Math.Max(g, b)),
                _ => (byte)((r * 77 + g * 150 + b * 29) >> 8)
            };
        }
        return gray;
    }

    public static bool IsDarkBackground(byte[] gray)
    {
        if (gray is null || gray.Length == 0) return false;
        long sum = 0;
        int count = 0;
        int step = Math.Max(1, gray.Length / 20000);
        for (int i = 0; i < gray.Length; i += step)
        {
            sum += gray[i];
            count++;
        }
        return count > 0 && sum / (double)count < 118.0;
    }

    /// <summary>Mean luma of a sub-rectangle (sampled). Used to judge polarity on the image content only.</summary>
    public static double RegionMean(byte[] gray, int width, int x0, int y0, int w, int h)
    {
        if (gray is null || width <= 0 || gray.Length == 0) return 255.0;
        int x1 = Math.Clamp(x0, 0, width);
        int y1 = Math.Clamp(y0, 0, gray.Length / width);
        int x2 = Math.Clamp(x0 + w, 0, width);
        int y2 = Math.Clamp(y0 + h, 0, gray.Length / width);
        if (x2 <= x1 || y2 <= y1) return 255.0;
        long sum = 0;
        int count = 0;
        int step = Math.Max(1, (int)Math.Sqrt((double)(x2 - x1) * (y2 - y1) / 4000.0));
        for (int y = y1; y < y2; y += step)
        {
            int row = y * width;
            for (int x = x1; x < x2; x += step)
            {
                sum += gray[row + x];
                count++;
            }
        }
        return count > 0 ? sum / (double)count : 255.0;
    }

    /// <summary>
    /// True when dark panels sit inside an otherwise light capture (a button or card on a page).
    /// Cell background is the histogram mode so light text on the panel does not hide it.
    /// </summary>
    public static bool HasDarkIslands(byte[] gray, int width, int height, int x0, int y0, int w, int h)
    {
        if (gray is null || w < 24 || h < 24 || width <= 0) return false;
        int cell = Math.Max(12, Math.Min(w, h) / 24);
        int gridW = (w + cell - 1) / cell;
        int gridH = (h + cell - 1) / cell;
        int dark = 0, light = 0;
        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                var histogram = new int[16];
                int sx = x0 + gx * cell, sy = y0 + gy * cell;
                int ex = Math.Min(x0 + w, sx + cell), ey = Math.Min(y0 + h, sy + cell);
                for (int y = sy; y < ey; y++)
                {
                    int row = y * width;
                    for (int x = sx; x < ex; x++) histogram[gray[row + x] >> 4]++;
                }
                int mode = 0;
                for (int i = 1; i < 16; i++) if (histogram[i] > histogram[mode]) mode = i;
                double background = mode * 16 + 8;
                if (background < 110.0) dark++;
                else if (background > 150.0) light++;
            }
        }
        int total = gridW * gridH;
        return dark > 0 && dark * 100 >= total && light * 100 >= total * 40;
    }

    private readonly record struct RegionCells(float[] Background, byte[] InvertedInk, int GridW, int GridH, int Cell);

    /// <summary>
    /// Classifies each cell by its histogram mode (the background) and by which side of that
    /// background carries ink: dark ink on a light page (normal), light ink on a dark or coloured
    /// panel (e.g. white text on a blue button), or light ink on a light/pastel panel.
    /// </summary>
    private static RegionCells AnalyzeRegionCells(byte[] gray, int width, int x0, int y0, int w, int h, int cell)
    {
        if (cell <= 0) cell = Math.Max(16, Math.Min(w, h) / 20);
        int gridW = (w + cell - 1) / cell;
        int gridH = (h + cell - 1) / cell;
        var background = new float[gridW * gridH];
        var inverted = new byte[gridW * gridH];
        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                var histogram = new int[16];
                int sx = x0 + gx * cell, sy = y0 + gy * cell;
                int ex = Math.Min(x0 + w, sx + cell), ey = Math.Min(y0 + h, sy + cell);
                int count = 0;
                for (int y = sy; y < ey; y++)
                {
                    int row = y * width;
                    for (int x = sx; x < ex; x++) { histogram[gray[row + x] >> 4]++; count++; }
                }
                int mode = 0;
                for (int i = 1; i < 16; i++) if (histogram[i] > histogram[mode]) mode = i;
                double backgroundLevel = mode * 16 + 8;
                int index = gy * gridW + gx;
                background[index] = (float)backgroundLevel;
                if (count == 0) continue;
                int bright = 0, dark = 0;
                // Light/pastel panels sit near white, so a fixed 45-level margin would exceed 255 and
                // never count bright ink; shrink the margin as the background approaches white.
                int hi = (int)Math.Min(255.0, backgroundLevel + Math.Min(45.0, Math.Max(10.0, 255.0 - backgroundLevel - 3.0)));
                int lo = (int)(backgroundLevel - 45);
                for (int y = sy; y < ey; y++)
                {
                    int row = y * width;
                    for (int x = sx; x < ex; x++)
                    {
                        int p = gray[row + x];
                        if (p >= hi) bright++;
                        else if (p <= lo) dark++;
                    }
                }
                if (backgroundLevel < 110 && bright >= Math.Max(2, count / 100))
                    inverted[index] = 1; // dark/coloured panel with light ink
                else if (backgroundLevel >= 110 && backgroundLevel <= 240 && bright >= Math.Max(4, count / 50) &&
                         bright * 10 > dark * 11)
                    inverted[index] = 1; // light/pastel panel whose ink is brighter than its background
            }
        }
        return new RegionCells(background, inverted, gridW, gridH, cell);
    }

    /// <summary>
    /// True when some region carries inverted ink (light text on a dark, coloured or light/pastel
    /// panel) so a polarity-normalized variant is worth building.
    /// </summary>
    public static bool HasInvertedRegions(byte[] gray, int width, int height, int x0, int y0, int w, int h)
    {
        if (gray is null || w < 16 || h < 16 || width <= 0 || height < 8) return false;
        RegionCells cells = AnalyzeRegionCells(gray, width, x0, y0, w, h, 0);
        foreach (byte flag in cells.InvertedInk) if (flag != 0) return true;
        return false;
    }

    /// <summary>
    /// Normalizes inverted ink so it reads like dark text on white paper: regions whose background
    /// is dark/coloured or a light panel with brighter ink are mapped relative to their local
    /// background with a smooth bilinear weight (no cell blocks or black borders), while normal
    /// light-page pixels stay exactly as they were. Dark panels are gated by a local box mean so
    /// white page pixels next to a panel edge are not flipped.
    /// </summary>
    public static byte[] PolarityNormalize(byte[] gray, int width, int height, int x0, int y0, int w, int h, out bool changed, int cell = 0)
    {
        if (width <= 0 || height <= 0 || gray.Length < width * height)
            throw new ArgumentException("Gray buffer is smaller than the image dimensions.");
        changed = false;
        RegionCells cells = AnalyzeRegionCells(gray, width, x0, y0, w, h, cell);
        int gridW = cells.GridW, gridH = cells.GridH;
        int usedCell = cells.Cell;
        var result = (byte[])gray.Clone();
        bool anyFlag = false;
        foreach (byte flag in cells.InvertedInk) if (flag != 0) { anyFlag = true; break; }
        if (!anyFlag) return result;
        // Local box mean (integral image) gates dark-panel flips: a pixel belongs to the panel only
        // when its neighbourhood is mostly dark, so white page pixels and the anti-aliased outer
        // edge of a button are left untouched (no dark outline ring around the button).
        int radius = Math.Max(3, Math.Min(10, usedCell / 5));
        long[] integral = BuildIntegral(gray, width, height, out int stride);
        double pageBackground = GlobalBackground(gray);
        int yStart = Math.Max(0, y0), yEnd = Math.Min(height, y0 + h);
        int xStart = Math.Max(0, x0), xEnd = Math.Min(width, x0 + w);
        for (int y = yStart; y < yEnd; y++)
        {
            int row = y * width;
            for (int x = xStart; x < xEnd; x++)
            {
                int gx = Math.Clamp((x - x0) / usedCell, 0, gridW - 1);
                int gy = Math.Clamp((y - y0) / usedCell, 0, gridH - 1);
                int index = gy * gridW + gx;
                // Edge cells of a dark panel are included so the panel border is not left un-inverted;
                // the box-mean gate below keeps the neighbouring page pixels of those cells untouched.
                bool ownFlag = cells.InvertedInk[index] != 0;
                double bg = cells.Background[index];
                bool darkRegion = bg < 128;
                if (!darkRegion && !ownFlag)
                {
                    double darkest = 255;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = gy + dy;
                        if (ny < 0 || ny >= gridH) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = gx + dx;
                            if (nx < 0 || nx >= gridW) continue;
                            int neighbor = ny * gridW + nx;
                            if (cells.InvertedInk[neighbor] != 0 && cells.Background[neighbor] < 128 &&
                                cells.Background[neighbor] < darkest)
                                darkest = cells.Background[neighbor];
                        }
                    }
                    if (darkest < 128)
                    {
                        darkRegion = true;
                        bg = darkest;
                    }
                }
                if (!darkRegion && !ownFlag) continue;
                if (bg < 1) bg = 1;
                int pixel = gray[row + x];
                double mapped;
                if (darkRegion)
                {
                    double span = Math.Max(1, 255 - bg);
                    // Majority vote of the neighbourhood: closer to the panel background than to the
                    // page background than to the page background. This keeps dark text on the light
                    // page (in a mixed edge cell) untouched and still flips the panel's edge rows.
                    double mean = BoxMean(integral, stride, width, height, x, y, radius);
                    if (mean >= (bg + pageBackground) / 2.0) continue;
                    double t = pixel >= bg ? Math.Min(1.0, (pixel - bg) / span) : 0.0;
                    mapped = t <= 0.5 ? 255.0 : 255.0 - Math.Min(1.0, (t - 0.5) / 0.35) * 255.0;
                }
                else
                {
                    if (pixel <= bg) continue;
                    double mean = BoxMean(integral, stride, width, height, x, y, radius);
                    // Only inside the light panel (a neighbourhood closer to the panel background than
                    // to the page background); page pixels of a mixed edge cell stay untouched.
                    if (mean >= (bg + pageBackground) / 2.0) continue;
                    double span = Math.Max(1, 255 - bg);
                    double t = Math.Min(1.0, (pixel - bg) / span);
                    mapped = 255 - t * 255;
                }
                byte output = (byte)Math.Clamp(Math.Round(mapped), 0, 255);
                if (output != pixel) { result[row + x] = output; changed = true; }
            }
        }
        return result;
    }

    /// <summary>Dominant luma of the whole buffer (the page background), sampled.</summary>
    private static double GlobalBackground(byte[] gray)
    {
        var histogram = new int[16];
        int step = Math.Max(1, gray.Length / 40000);
        for (int i = 0; i < gray.Length; i += step) histogram[gray[i] >> 4]++;
        int mode = 0;
        for (int i = 1; i < 16; i++) if (histogram[i] > histogram[mode]) mode = i;
        return mode * 16 + 8;
    }

    private static long[] BuildIntegral(byte[] gray, int width, int height, out int stride)
    {
        stride = width + 1;
        var integral = new long[stride * (height + 1)];
        for (int y = 0; y < height; y++)
        {
            long rowSum = 0;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                rowSum += gray[row + x];
                integral[(y + 1) * stride + x + 1] = integral[y * stride + x + 1] + rowSum;
            }
        }
        return integral;
    }

    private static double BoxMean(long[] integral, int stride, int width, int height, int x, int y, int radius)
    {
        int x1 = Math.Max(0, x - radius), y1 = Math.Max(0, y - radius);
        int x2 = Math.Min(width - 1, x + radius), y2 = Math.Min(height - 1, y + radius);
        long sum = integral[(y2 + 1) * stride + x2 + 1] - integral[y1 * stride + x2 + 1]
                 - integral[(y2 + 1) * stride + x1] + integral[y1 * stride + x1];
        long count = (long)(x2 - x1 + 1) * (y2 - y1 + 1);
        return count > 0 ? sum / (double)count : 255.0;
    }

    private static float SampleGrid(byte[] grid, int gridW, int gridH, int cell, int x, int y)
    {
        if (gridW == 1 && gridH == 1) return grid[0];
        double fx = (x + 0.5) / cell - 0.5;
        double fy = (y + 0.5) / cell - 0.5;
        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
        double tx = fx - x0, ty = fy - y0;
        int x1 = Math.Clamp(x0 + 1, 0, gridW - 1);
        int y1 = Math.Clamp(y0 + 1, 0, gridH - 1);
        x0 = Math.Clamp(x0, 0, gridW - 1);
        y0 = Math.Clamp(y0, 0, gridH - 1);
        double top = grid[y0 * gridW + x0] * (1 - tx) + grid[y0 * gridW + x1] * tx;
        double bottom = grid[y1 * gridW + x0] * (1 - tx) + grid[y1 * gridW + x1] * tx;
        return (float)(top * (1 - ty) + bottom * ty);
    }


    /// <summary>
    /// True when saturated ink sits on a background of similar luma, which a plain luma conversion
    /// washes out (e.g. red text on a grey card). A min/max channel conversion keeps it readable.
    /// </summary>
    public static bool HasLowLumaColor(byte[] bgra, int width, int height, int x0, int y0, int w, int h)
    {
        if (bgra is null || width <= 0 || w < 16 || h < 16 || bgra.Length < width * height * 4) return false;
        int cell = Math.Max(48, Math.Min(w, h) / 6);
        int gridW = (w + cell - 1) / cell;
        int gridH = (h + cell - 1) / cell;
        var background = new float[gridW * gridH];
        for (int gy = 0; gy < gridH; gy++)
        {
            for (int gx = 0; gx < gridW; gx++)
            {
                long sum = 0;
                int count = 0;
                int sx = x0 + gx * cell, sy = y0 + gy * cell;
                int ex = Math.Min(x0 + w, sx + cell), ey = Math.Min(y0 + h, sy + cell);
                for (int y = sy; y < ey; y += 2)
                {
                    for (int x = sx; x < ex; x += 2)
                    {
                        int p = (y * width + x) * 4;
                        sum += (bgra[p + 2] * 77 + bgra[p + 1] * 150 + bgra[p] * 29) >> 8;
                        count++;
                    }
                }
                background[gy * gridW + gx] = count > 0 ? (float)sum / count : 255f;
            }
        }
        int sampled = 0, lowContrastColor = 0;
        // Compare ink against the page background (median cell), not the local cell: a light
        // coloured button is its own background and must not count as low-contrast ink.
        var sortedCells = (float[])background.Clone();
        Array.Sort(sortedCells);
        float pageBackground = sortedCells[sortedCells.Length / 2];
        for (int y = y0; y < y0 + h; y += 2)
        {
            int gy = Math.Clamp((y - y0) / cell, 0, gridH - 1);
            for (int x = x0; x < x0 + w; x += 2)
            {
                int p = (y * width + x) * 4;
                int b = bgra[p], g = bgra[p + 1], r = bgra[p + 2];
                int spread = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                int luma = (r * 77 + g * 150 + b * 29) >> 8;
                int gx = Math.Clamp((x - x0) / cell, 0, gridW - 1);
                sampled++;
                if (spread >= 60 && Math.Abs(luma - pageBackground) <= 40f) lowContrastColor++;
            }
        }
        return sampled > 0 && lowContrastColor * 1000 >= sampled * 4;
    }

    /// <summary>
    /// Estimates the height of a text line in pixels from a horizontal ink projection. Returns 0
    /// when the image has no clear line structure (photos, blank areas).
    /// </summary>
    public static int EstimateTextHeight(byte[] gray, int width, int height)
    {
        if (gray is null || width < 16 || height < 8 || gray.Length < width * height) return 0;
        int threshold = OtsuThreshold(gray, width * height);
        int minInk = Math.Max(2, width / 400);
        var runs = new List<int>();
        int start = -1;
        for (int y = 0; y <= height; y++)
        {
            bool filled = false;
            if (y < height)
            {
                int row = y * width;
                int count = 0;
                for (int x = 0; x < width; x++) if (gray[row + x] <= threshold) count++;
                filled = count >= minInk;
            }
            if (filled && start < 0) start = y;
            else if (!filled && start >= 0)
            {
                int length = y - start;
                if (length >= 4 && length <= Math.Min(200, height) && !IsSolidRun(gray, width, threshold, start, length))
                    runs.Add(length);
                start = -1;
            }
        }
        if (runs.Count == 0) return 0;
        runs.Sort();
        return runs[runs.Count / 2];
    }

    /// <summary>A filled button or card is a dark run but not a text line: its rows stay solid across a wide span.</summary>
    private static bool IsSolidRun(byte[] gray, int width, int threshold, int top, int length)
    {
        var spans = new int[length];
        for (int i = 0; i < length; i++)
        {
            int row = (top + i) * width;
            int best = 0, current = 0;
            for (int x = 0; x < width; x++)
            {
                if (gray[row + x] <= threshold)
                {
                    current++;
                    if (current > best) best = current;
                }
                else
                {
                    current = 0;
                }
            }
            spans[i] = best;
        }
        Array.Sort(spans);
        return spans[length / 2] > Math.Max(24, length * 2.5);
    }

    /// <summary>
    /// Decides the page polarity from the ink that actually differs from the background: bright ink
    /// on a dark page must be inverted, dark ink on a light page must not. A mid-grey page with
    /// coloured text of similar luma keeps its polarity.
    /// </summary>
    public static bool ShouldInvert(byte[] gray, int width, int height, int x0, int y0, int w, int h)
    {
        if (gray is null || w < 8 || h < 8 || width <= 0) return false;
        var histogram = new int[256];
        int sampled = 0;
        int step = Math.Max(1, (int)Math.Sqrt((double)w * h / 60000.0));
        for (int y = y0; y < y0 + h; y += step)
        {
            int row = y * width;
            for (int x = x0; x < x0 + w; x += step)
            {
                histogram[gray[row + x]]++;
                sampled++;
            }
        }
        int half = sampled / 2, acc = 0, background = 255;
        for (int i = 0; i < 256; i++)
        {
            acc += histogram[i];
            if (acc >= half) { background = i; break; }
        }
        int dark = 0, bright = 0;
        for (int i = 0; i < 256; i++)
        {
            if (i <= background - 50) dark += histogram[i];
            else if (i >= background + 50) bright += histogram[i];
        }
        return bright > dark * 1.2 && bright * 1000 >= sampled;
    }

    /// <summary>Sets a border ring back to white after a polarity inversion so the page has no dark frame.</summary>
    public static void ClearBorder(byte[] gray, int width, int height, int border)
    {
        if (border <= 0) return;
        border = Math.Min(border, Math.Min(width, height) / 2);
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            if (y < border || y >= height - border)
            {
                for (int x = 0; x < width; x++) gray[row + x] = 255;
            }
            else
            {
                for (int x = 0; x < border; x++) gray[row + x] = 255;
                for (int x = width - border; x < width; x++) gray[row + x] = 255;
            }
        }
    }

    public static bool IsDarkRegion(byte[] gray, int width, int x0, int y0, int w, int h) =>
        RegionMean(gray, width, x0, y0, w, h) < 118.0;

    /// <summary>True when dark and light background tiles coexist (split-screen or mixed-theme capture).</summary>
    public static bool HasMixedBackground(byte[] gray, int width, int x0, int y0, int w, int h)
    {
        if (w < 24 || h < 24) return false;
        int tileW = w / 3, tileH = h / 3;
        int dark = 0, light = 0;
        for (int ty = 0; ty < 3; ty++)
        {
            for (int tx = 0; tx < 3; tx++)
            {
                double mean = RegionMean(gray, width, x0 + tx * tileW, y0 + ty * tileH, tileW, tileH);
                if (mean < 105.0) dark++;
                else if (mean > 150.0) light++;
            }
        }
        return dark > 0 && light > 0;
    }

    public static byte[] Invert(byte[] gray)
    {
        var result = new byte[gray.Length];
        for (int i = 0; i < gray.Length; i++) result[i] = (byte)(255 - gray[i]);
        return result;
    }

    public static byte[] ContrastStretch(byte[] gray)
    {
        if (gray is null || gray.Length == 0) return Array.Empty<byte>();
        var histogram = new int[256];
        foreach (byte value in gray) histogram[value]++;

        int total = gray.Length;
        int low = Percentile(histogram, total, 0.002);
        int high = Percentile(histogram, total, 0.998);
        int min = 0;
        while (min < 255 && histogram[min] == 0) min++;
        int max = 255;
        while (max > 0 && histogram[max] == 0) max--;

        if (high - low < 16)
        {
            low = min;
            high = max;
        }
        if (high - low < 8)
        {
            int mid = (min + max) / 2;
            low = Math.Max(0, mid - 32);
            high = Math.Min(255, mid + 32);
        }
        if (high <= low) return (byte[])gray.Clone();

        double scale = 255.0 / (high - low);
        var result = new byte[gray.Length];
        for (int i = 0; i < gray.Length; i++)
        {
            double mapped = (gray[i] - low) * scale;
            result[i] = (byte)(mapped <= 0 ? 0 : mapped >= 255 ? 255 : Math.Round(mapped));
        }
        return result;
    }

    /// <summary>Estimates a slow illumination gradient and divides it out, turning the paper white.</summary>
    public static byte[] NormalizeBackground(byte[] gray, int width, int height, int cell = 0)
    {
        if (width <= 0 || height <= 0 || gray.Length < width * height)
            throw new ArgumentException("Gray buffer is smaller than the image dimensions.");
        if (cell <= 0) cell = Math.Max(8, Math.Min(width, height) / 48);
        float[] grid = BuildGrid(gray, width, height, cell, out int gridW, out int gridH);
        var result = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                double background = Bilinear(grid, gridW, gridH, cell, x, y);
                if (background < 24) background = 24;
                double mapped = gray[row + x] * 255.0 / background;
                result[row + x] = (byte)(mapped <= 0 ? 0 : mapped >= 255 ? 255 : Math.Round(mapped));
            }
        }
        return result;
    }

    /// <summary>Normalizes local mean and standard deviation so low-contrast text becomes visible.</summary>
    public static byte[] LocalContrastNormalize(byte[] gray, int width, int height, int cell = 0)
    {
        if (width <= 0 || height <= 0 || gray.Length < width * height)
            throw new ArgumentException("Gray buffer is smaller than the image dimensions.");
        if (cell <= 0) cell = Math.Max(8, Math.Min(width, height) / 48);
        BuildStats(gray, width, height, cell, out int gridW, out int gridH, out float[] mean, out float[] deviation);
        var result = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                double m = Bilinear(mean, gridW, gridH, cell, x, y);
                double s = Bilinear(deviation, gridW, gridH, cell, x, y);
                double mapped = 128 + (gray[row + x] - m) * 96.0 / Math.Max(s, 24.0);
                result[row + x] = (byte)(mapped <= 0 ? 0 : mapped >= 255 ? 255 : Math.Round(mapped));
            }
        }
        return result;
    }

    /// <summary>Sauvola-style local adaptive thresholding (dark text on light background).</summary>
    public static byte[] AdaptiveThreshold(byte[] gray, int width, int height, double k = 0.2, int cell = 0)
    {
        if (width <= 0 || height <= 0 || gray.Length < width * height)
            throw new ArgumentException("Gray buffer is smaller than the image dimensions.");
        if (cell <= 0) cell = Math.Max(8, Math.Min(width, height) / 48);
        BuildStats(gray, width, height, cell, out int gridW, out int gridH, out float[] mean, out float[] deviation);
        var result = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                double m = Bilinear(mean, gridW, gridH, cell, x, y);
                double s = Bilinear(deviation, gridW, gridH, cell, x, y);
                double threshold = m * (1.0 + k * (s / 128.0 - 1.0));
                threshold = Math.Clamp(threshold, 16, 248);
                result[row + x] = gray[row + x] <= threshold ? (byte)0 : (byte)255;
            }
        }
        return result;
    }

    private static void BuildStats(byte[] gray, int width, int height, int cell,
        out int gridW, out int gridH, out float[] mean, out float[] deviation)
    {
        gridW = (width + cell - 1) / cell;
        gridH = (height + cell - 1) / cell;
        var sums = new double[gridW * gridH];
        var sumsSq = new double[gridW * gridH];
        var counts = new int[gridW * gridH];
        for (int y = 0; y < height; y++)
        {
            int gy = y / cell;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int index = gy * gridW + x / cell;
                double v = gray[row + x];
                sums[index] += v;
                sumsSq[index] += v * v;
                counts[index]++;
            }
        }
        mean = new float[gridW * gridH];
        deviation = new float[gridW * gridH];
        for (int i = 0; i < mean.Length; i++)
        {
            if (counts[i] == 0)
            {
                mean[i] = 255f;
                deviation[i] = 0f;
                continue;
            }
            double m = sums[i] / counts[i];
            double variance = sumsSq[i] / counts[i] - m * m;
            mean[i] = (float)m;
            deviation[i] = (float)Math.Sqrt(Math.Max(0, variance));
        }
    }

    public static byte[] Binarize(byte[] gray, int width, int height, int cell = 0)
    {
        if (width <= 0 || height <= 0 || gray.Length < width * height)
            throw new ArgumentException("Gray buffer is smaller than the image dimensions.");
        int threshold = OtsuThreshold(gray, width * height);
        if (cell <= 0) cell = Math.Max(8, Math.Min(width, height) / 48);
        float[] grid = BuildGrid(gray, width, height, cell, out int gridW, out int gridH);
        var result = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int localBackground = (int)Math.Round(Bilinear(grid, gridW, gridH, cell, x, y));
                int localThreshold = Math.Min(threshold, localBackground - 20);
                if (localThreshold < 48) localThreshold = threshold;
                result[row + x] = gray[row + x] <= localThreshold ? (byte)0 : (byte)255;
            }
        }
        return result;
    }

    /// <summary>Removes isolated dark specks and fills isolated white holes in a binary image.</summary>
    public static void RemoveSpeckles(byte[] binary, int width, int height)
    {
        if (width < 3 || height < 3 || binary.Length < width * height) return;
        var copy = (byte[])binary.Clone();
        for (int y = 1; y < height - 1; y++)
        {
            int row = y * width;
            for (int x = 1; x < width - 1; x++)
            {
                int i = row + x;
                int dark = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int r = i + dy * width;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        if (copy[r + dx] < 128) dark++;
                    }
                }
                bool isDark = copy[i] < 128;
                if (isDark && dark <= 1) binary[i] = 255;
                else if (!isDark && dark >= 7) binary[i] = 0;
            }
        }
    }

    /// <summary>
    /// Returns the rotation (degrees) to apply with <see cref="Rotate"/> so text lines become horizontal.
    /// Screenshots normally return 0; small tilts from photos are corrected.
    /// </summary>
    public static double EstimateSkew(byte[] gray, int width, int height)
    {
        if (width < 32 || height < 32 || gray.Length < width * height) return 0;
        int step = Math.Max(1, Math.Min(width, height) / 260);
        var xs = new List<float>();
        var ys = new List<float>();
        float cx = (width - 1) / 2f;
        float cy = (height - 1) / 2f;
        for (int y = 0; y < height; y += step)
        {
            int row = y * width;
            for (int x = 0; x < width; x += step)
            {
                if (gray[row + x] >= 128) continue;
                xs.Add(x - cx);
                ys.Add(y - cy);
            }
        }
        if (xs.Count < 40) return 0;
        // Mostly dark samples (a panel, a photo, an inverted crop) are not text rows.
        if (xs.Count > 0.35 * ((width + step - 1) / step) * ((height + step - 1) / step)) return 0;

        int radius = (int)Math.Ceiling(Math.Sqrt(width * (double)width + height * (double)height)) + 2;
        int bins = radius * 2 + 3;
        var histogram = new int[bins];
        double bestAngle = 0;
        double bestScore = double.MinValue;
        double zeroScore = 0;
        const double maxAngle = 4.0;
        const double stepAngle = 0.5;
        for (double angle = -maxAngle; angle <= maxAngle + 0.001; angle += stepAngle)
        {
            Array.Clear(histogram, 0, histogram.Length);
            double rad = angle * Math.PI / 180.0;
            double sin = Math.Sin(rad);
            double cos = Math.Cos(rad);
            for (int i = 0; i < xs.Count; i++)
            {
                double projected = -xs[i] * sin + ys[i] * cos;
                int bin = (int)Math.Round(projected) + radius + 1;
                if (bin >= 0 && bin < bins) histogram[bin]++;
            }
            double score = 0;
            for (int i = 0; i < bins; i++) score += (double)histogram[i] * histogram[i];
            if (Math.Abs(angle) < 0.0001) zeroScore = score;
            if (score > bestScore)
            {
                bestScore = score;
                bestAngle = angle;
            }
        }
        if (Math.Abs(bestAngle) < 0.5) return 0;
        // A strong tilt must clearly beat the level projection; otherwise the dark pixels are
        // probably a panel or a photo and rotating would only damage the crop.
        if (zeroScore > 0 && bestScore < zeroScore * 1.03) return 0;
        // Projection aligns lines when rotated by -bestAngle.
        return -bestAngle;
    }

    public static byte[] Rotate(byte[] gray, int width, int height, double angleDegrees, out int newWidth, out int newHeight)
    {
        if (Math.Abs(angleDegrees) < 0.01)
        {
            newWidth = width;
            newHeight = height;
            return (byte[])gray.Clone();
        }
        double rad = angleDegrees * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        newWidth = Math.Max(1, (int)Math.Ceiling(Math.Abs(width * cos) + Math.Abs(height * sin)));
        newHeight = Math.Max(1, (int)Math.Ceiling(Math.Abs(width * sin) + Math.Abs(height * cos)));
        var result = new byte[newWidth * newHeight];
        double scx = (width - 1) / 2.0;
        double scy = (height - 1) / 2.0;
        double dcx = (newWidth - 1) / 2.0;
        double dcy = (newHeight - 1) / 2.0;
        for (int y = 0; y < newHeight; y++)
        {
            double dy = y - dcy;
            for (int x = 0; x < newWidth; x++)
            {
                double dx = x - dcx;
                double sx = dx * cos + dy * sin + scx;
                double sy = -dx * sin + dy * cos + scy;
                result[y * newWidth + x] = SampleBilinear(gray, width, height, sx, sy);
            }
        }
        return result;
    }

    private static int Percentile(int[] histogram, int total, double fraction)
    {
        int target = Math.Max(1, (int)Math.Round(total * fraction));
        int cumulative = 0;
        for (int i = 0; i < histogram.Length; i++)
        {
            cumulative += histogram[i];
            if (cumulative >= target) return i;
        }
        return histogram.Length - 1;
    }

    private static float[] BuildGrid(byte[] gray, int width, int height, int cell, out int gridW, out int gridH)
    {
        gridW = (width + cell - 1) / cell;
        gridH = (height + cell - 1) / cell;
        var sums = new double[gridW * gridH];
        var counts = new int[gridW * gridH];
        for (int y = 0; y < height; y++)
        {
            int gy = y / cell;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int index = gy * gridW + x / cell;
                sums[index] += gray[row + x];
                counts[index]++;
            }
        }
        var grid = new float[gridW * gridH];
        for (int i = 0; i < grid.Length; i++)
            grid[i] = counts[i] == 0 ? 255f : (float)(sums[i] / counts[i]);
        return grid;
    }

    private static double Bilinear(float[] grid, int gridW, int gridH, int cell, int x, int y)
    {
        if (gridW == 1 && gridH == 1) return grid[0];
        double gx = (x + 0.5) / cell - 0.5;
        double gy = (y + 0.5) / cell - 0.5;
        int x0 = (int)Math.Floor(gx);
        int y0 = (int)Math.Floor(gy);
        double fx = gx - x0;
        double fy = gy - y0;
        int x1 = Math.Clamp(x0 + 1, 0, gridW - 1);
        int y1 = Math.Clamp(y0 + 1, 0, gridH - 1);
        x0 = Math.Clamp(x0, 0, gridW - 1);
        y0 = Math.Clamp(y0, 0, gridH - 1);
        double top = grid[y0 * gridW + x0] * (1 - fx) + grid[y0 * gridW + x1] * fx;
        double bottom = grid[y1 * gridW + x0] * (1 - fx) + grid[y1 * gridW + x1] * fx;
        return top * (1 - fy) + bottom * fy;
    }

    private static int OtsuThreshold(byte[] gray, int length)
    {
        var histogram = new int[256];
        for (int i = 0; i < length; i++) histogram[gray[i]]++;
        double sumAll = 0;
        for (int i = 0; i < 256; i++) sumAll += i * (double)histogram[i];
        double sumBackground = 0;
        int weightBackground = 0;
        double bestVariance = -1;
        int threshold = 128;
        for (int i = 0; i < 256; i++)
        {
            weightBackground += histogram[i];
            if (weightBackground == 0) continue;
            int weightForeground = length - weightBackground;
            if (weightForeground == 0) break;
            sumBackground += i * (double)histogram[i];
            double meanBackground = sumBackground / weightBackground;
            double meanForeground = (sumAll - sumBackground) / weightForeground;
            double diff = meanBackground - meanForeground;
            double variance = weightBackground * (double)weightForeground * diff * diff;
            if (variance > bestVariance)
            {
                bestVariance = variance;
                threshold = i;
            }
        }
        return Math.Clamp(threshold, 50, 220);
    }

    private static byte SampleBilinear(byte[] gray, int width, int height, double x, double y)
    {
        if (x < 0 || y < 0 || x > width - 1 || y > height - 1) return 255;
        int x0 = (int)Math.Floor(x);
        int y0 = (int)Math.Floor(y);
        int x1 = Math.Min(width - 1, x0 + 1);
        int y1 = Math.Min(height - 1, y0 + 1);
        double fx = x - x0;
        double fy = y - y0;
        double top = gray[y0 * width + x0] * (1 - fx) + gray[y0 * width + x1] * fx;
        double bottom = gray[y1 * width + x0] * (1 - fx) + gray[y1 * width + x1] * fx;
        return (byte)Math.Round(top * (1 - fy) + bottom * fy);
    }
}
