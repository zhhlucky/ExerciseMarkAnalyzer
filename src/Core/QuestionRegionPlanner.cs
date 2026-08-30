using System.Linq;

namespace ExerciseMarkAnalyzer.Core
{
    /// <summary>
    /// Conservative rules for combining numbered anchors with layout regions.
    /// </summary>
    public static class QuestionRegionPlanner
    {
        public static bool ShouldCompleteMissingLeadingQuestion(
            QuestionAnchorDetectionResult anchorDetection,
            QuestionDetectionResult layoutDetection)
        {
            if (anchorDetection == null ||
                anchorDetection.Anchors == null ||
                layoutDetection == null ||
                layoutDetection.ColumnCount != 1 ||
                layoutDetection.Confidence < 0.62 ||
                layoutDetection.Regions == null)
            {
                return false;
            }

            var primary = anchorDetection.Anchors
                .Where(item =>
                    item != null &&
                    item.Level == QuestionAnchorLevel.Primary)
                .OrderBy(item => item.AnchorBounds.Y)
                .ToList();
            if (primary.Count < 3 ||
                layoutDetection.Regions.Count != primary.Count + 1)
            {
                return false;
            }

            for (var index = 0;
                index < primary.Count;
                index++)
            {
                int number;
                if (!int.TryParse(
                    primary[index].LocalLabel,
                    out number) ||
                    number != index + 2)
                {
                    return false;
                }

                var anchorCenter =
                    primary[index].AnchorBounds.Y +
                    primary[index].AnchorBounds.Height * 0.5;
                var layoutRegion =
                    layoutDetection.Regions[index + 1];
                if (anchorCenter <
                        layoutRegion.Y - 0.035 ||
                    anchorCenter >
                        layoutRegion.Bottom + 0.035)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
