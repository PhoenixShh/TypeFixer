namespace TypeFlow.Core;

/// <summary>One contiguous piece of a text line (a line or a column fragment) with its box.</summary>
public sealed record OcrTextSegment(string Text, int X1, int Y1, int X2, int Y2);

/// <summary>
/// Recursive XY-cut reading order for OCR line segments. Chooses the widest whitespace gap at each
/// step (a vertical gutter wider than a few line heights is capped so label/value rows still split
/// row-wise), and orders columns right-to-left on RTL pages.
/// </summary>
public static class OcrReadingOrder
{
    public static IReadOnlyList<OcrTextSegment> Order(IReadOnlyList<OcrTextSegment> segments, bool rtl)
    {
        if (segments is null || segments.Count <= 1) return segments ?? Array.Empty<OcrTextSegment>();
        var result = new List<OcrTextSegment>(segments.Count);
        OrderRange(segments, rtl, result, 0);
        return result;
    }

    private static void OrderRange(IReadOnlyList<OcrTextSegment> items, bool rtl, List<OcrTextSegment> output, int depth)
    {
        if (items.Count <= 1 || depth > 12)
        {
            output.AddRange(items);
            return;
        }
        double median = MedianHeight(items);
        (List<OcrTextSegment> Above, List<OcrTextSegment> Below, double Gap) horizontal = BestHorizontalCut(items);
        (List<OcrTextSegment> Left, List<OcrTextSegment> Right, double Gap) vertical = BestVerticalCut(items);
        // A horizontal gap of at least ~one line height separates rows or paragraphs; only when
        // lines are tightly stacked (two-column text) does the vertical gutter win.
        if (horizontal.Gap >= Math.Max(4, median * 0.9))
        {
            OrderRange(horizontal.Above, rtl, output, depth + 1);
            OrderRange(horizontal.Below, rtl, output, depth + 1);
            return;
        }
        if (vertical.Gap >= Math.Max(4, median * 0.8))
        {
            if (rtl)
            {
                OrderRange(vertical.Right, rtl, output, depth + 1);
                OrderRange(vertical.Left, rtl, output, depth + 1);
            }
            else
            {
                OrderRange(vertical.Left, rtl, output, depth + 1);
                OrderRange(vertical.Right, rtl, output, depth + 1);
            }
            return;
        }
        output.AddRange(BandSort(items, rtl));
    }

    private static double MedianHeight(IReadOnlyList<OcrTextSegment> items)
    {
        var heights = items.Select(i => Math.Max(1, i.Y2 - i.Y1)).OrderBy(h => h).ToList();
        return heights[heights.Count / 2];
    }

    /// <summary>Largest horizontal whitespace band that separates every item into above or below.</summary>
    private static (List<OcrTextSegment> Above, List<OcrTextSegment> Below, double Gap) BestHorizontalCut(IReadOnlyList<OcrTextSegment> items)
    {
        var byTop = items.OrderBy(i => i.Y1).ToList();
        int bestIndex = -1;
        double bestGap = 0;
        int maxBottom = int.MinValue;
        for (int i = 0; i < byTop.Count - 1; i++)
        {
            maxBottom = Math.Max(maxBottom, byTop[i].Y2);
            double gap = byTop[i + 1].Y1 - maxBottom;
            if (gap > bestGap)
            {
                bestGap = gap;
                bestIndex = i + 1;
            }
        }
        if (bestIndex < 0) return (new List<OcrTextSegment>(), new List<OcrTextSegment>(), 0);
        return (byTop.Take(bestIndex).ToList(), byTop.Skip(bestIndex).ToList(), bestGap);
    }

    /// <summary>Largest vertical whitespace band that separates every item into left or right.</summary>
    private static (List<OcrTextSegment> Left, List<OcrTextSegment> Right, double Gap) BestVerticalCut(IReadOnlyList<OcrTextSegment> items)
    {
        var byLeft = items.OrderBy(i => i.X1).ToList();
        int bestIndex = -1;
        double bestGap = 0;
        int maxRight = int.MinValue;
        for (int i = 0; i < byLeft.Count - 1; i++)
        {
            maxRight = Math.Max(maxRight, byLeft[i].X2);
            double gap = byLeft[i + 1].X1 - maxRight;
            if (gap > bestGap)
            {
                bestGap = gap;
                bestIndex = i + 1;
            }
        }
        if (bestIndex < 0) return (new List<OcrTextSegment>(), new List<OcrTextSegment>(), 0);
        return (byLeft.Take(bestIndex).ToList(), byLeft.Skip(bestIndex).ToList(), bestGap);
    }

    private static List<OcrTextSegment> BandSort(IReadOnlyList<OcrTextSegment> items, bool rtl)
    {
        double median = MedianHeight(items);
        var byCenter = items.OrderBy(i => (i.Y1 + i.Y2) / 2.0).ToList();
        var result = new List<OcrTextSegment>(items.Count);
        int index = 0;
        while (index < byCenter.Count)
        {
            double bandStart = (byCenter[index].Y1 + byCenter[index].Y2) / 2.0;
            var band = new List<OcrTextSegment>();
            int next = index;
            while (next < byCenter.Count)
            {
                double center = (byCenter[next].Y1 + byCenter[next].Y2) / 2.0;
                if (band.Count > 0 && center - bandStart > Math.Max(2, median * 0.6)) break;
                band.Add(byCenter[next]);
                next++;
            }
            result.AddRange(rtl
                ? band.OrderByDescending(i => (i.X1 + i.X2) / 2.0)
                : band.OrderBy(i => (i.X1 + i.X2) / 2.0));
            index = next;
        }
        return result;
    }
}
