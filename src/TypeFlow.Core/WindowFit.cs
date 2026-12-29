namespace TypeFlow.Core;

public readonly record struct WindowFitResult(double Width, double Height, double MinWidth, double MinHeight, bool NeedsScroll);

/// <summary>
/// Chooses the smallest candidate window width whose measured content fits the work area and
/// clamps the result to the desktop. Pure math so it can be unit tested without WPF.
/// </summary>
public static class WindowFit
{
    public static WindowFitResult Compute(
        IReadOnlyList<(double Width, double Height)> measurements,
        double workWidth,
        double workHeight,
        double margin = 16,
        double minimumWidth = 320,
        double minimumHeight = 240)
    {
        double maxWidth = Math.Max(minimumWidth, workWidth - margin * 2);
        double maxHeight = Math.Max(minimumHeight, workHeight - margin * 2);
        double baseMinWidth = Math.Min(Math.Max(1, minimumWidth), maxWidth);
        double baseMinHeight = Math.Min(Math.Max(1, minimumHeight), maxHeight);

        var candidates = new List<(double Width, double RawHeight)>();
        if (measurements is not null)
        {
            foreach ((double w, double h) in measurements)
            {
                if (!double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0) continue;
                candidates.Add((Math.Clamp(w, baseMinWidth, maxWidth), h));
            }
        }
        if (candidates.Count == 0)
            return new WindowFitResult(baseMinWidth, baseMinHeight, baseMinWidth, baseMinHeight, false);

        candidates.Sort((a, b) =>
        {
            int byWidth = a.Width.CompareTo(b.Width);
            return byWidth != 0 ? byWidth : a.RawHeight.CompareTo(b.RawHeight);
        });

        // First (narrowest) candidate whose content height fits the available work area.
        foreach ((double width, double rawHeight) in candidates)
        {
            if (rawHeight <= maxHeight + 0.5)
            {
                double height = Math.Clamp(rawHeight, baseMinHeight, maxHeight);
                return new WindowFitResult(width, height, width, height, false);
            }
        }

        // Nothing fits vertically: take the candidate that needs the least growth/scrolling
        // (smallest raw height, then narrowest) and clamp to the work area.
        (double bestWidth, double bestRawHeight) = candidates[0];
        foreach ((double width, double rawHeight) in candidates)
        {
            if (rawHeight < bestRawHeight - 0.5) (bestWidth, bestRawHeight) = (width, rawHeight);
        }
        return new WindowFitResult(bestWidth, maxHeight, bestWidth, baseMinHeight, true);
    }
}
