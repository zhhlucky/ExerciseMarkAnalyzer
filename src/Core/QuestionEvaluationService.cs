using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ExerciseMarkAnalyzer.Core
{
    /// <summary>
    /// Evaluates one logical question. Multi-answer questions are classified
    /// one answer area at a time and then aggregated. Whole-question items
    /// (including drawing and solution questions) remain one indivisible
    /// region, so an error mark anywhere inside that region makes the item
    /// incorrect.
    /// </summary>
    public static class QuestionEvaluationService
    {
        public static IList<QuestionResult> Evaluate(
            Bitmap alignedImage,
            QuestionRegion question)
        {
            return Evaluate(alignedImage, question, null, 0);
        }

        public static IList<QuestionResult> Evaluate(
            Bitmap alignedImage,
            QuestionRegion question,
            RedSuppressionMask suppressionMask,
            int tolerancePixels)
        {
            if (alignedImage == null)
            {
                throw new ArgumentNullException("alignedImage");
            }
            if (question == null)
            {
                throw new ArgumentNullException("question");
            }

            var results = new List<QuestionResult>();
            List<QuestionRegion> answerAreas = GetEnabledAnswerAreas(question);
            if (UsesAnswerAreas(question, answerAreas))
            {
                foreach (QuestionRegion area in answerAreas)
                {
                    ClassificationResult classification =
                        suppressionMask == null
                            ? MarkClassifier.Classify(
                                alignedImage,
                                area.Bounds)
                            : MarkClassifier.Classify(
                                alignedImage,
                                area.Bounds,
                                suppressionMask,
                                tolerancePixels);
                    QuestionResult result =
                        classification.ToQuestionResult(
                            area.Id,
                            area.Number);
                    result.ParentQuestionId = question.Id;
                    result.IsAnswerArea = true;
                    results.Add(result);
                }

                QuestionResult aggregate =
                    Aggregate(question, results);
                if (answerAreas.Count > 0)
                {
                    ClassificationResult wholeGuard =
                        suppressionMask == null
                            ? MarkClassifier.ClassifyStrictAnyError(
                                alignedImage,
                                question.Bounds)
                            : MarkClassifier.ClassifyStrictAnyError(
                                alignedImage,
                                question.Bounds,
                                suppressionMask,
                                tolerancePixels);
                    aggregate.WholeQuestionGuardDecision =
                        wholeGuard.Decision;
                    aggregate.WholeQuestionGuardConfidence =
                        wholeGuard.Confidence;
                    aggregate.WholeQuestionGuardMarkKind =
                        wholeGuard.MarkKind;
                    aggregate.WholeQuestionGuardRequiresReview =
                        wholeGuard.IsAnomaly;
                    ApplyWholeQuestionGuard(
                        aggregate,
                        wholeGuard);
                }
                results.Add(aggregate);
                return results;
            }

            ClassificationResult whole =
                EvaluateWholeRegion(
                    alignedImage,
                    question,
                    suppressionMask,
                    tolerancePixels);
            QuestionResult wholeResult =
                whole.ToQuestionResult(
                    question.Id,
                    question.Number);
            wholeResult.ParentQuestionId = null;
            wholeResult.IsAnswerArea = false;
            results.Add(wholeResult);
            return results;
        }

        public static QuestionResult Aggregate(
            QuestionRegion parent,
            IList<QuestionResult> areaResults)
        {
            if (parent == null)
            {
                throw new ArgumentNullException("parent");
            }

            List<QuestionResult> areas =
                (areaResults ?? new List<QuestionResult>())
                .Where(item =>
                    item != null &&
                    string.Equals(
                        item.ParentQuestionId,
                        parent.Id,
                        StringComparison.OrdinalIgnoreCase))
                .ToList();

            var aggregate = new QuestionResult
            {
                QuestionId = parent.Id,
                QuestionNumber = parent.Number,
                ParentQuestionId = null,
                IsAnswerArea = false
            };

            if (areas.Count == 0)
            {
                aggregate.Confidence = 0.0;
                aggregate.MarkKind = RedMarkKind.Unknown;
                aggregate.RecognitionNote =
                    "多空题没有可用的答案区域，需要教师检查题框。";
                aggregate.RequiresReview = true;
                aggregate.SetAutomaticDecision(QuestionDecision.Unknown);
                return aggregate;
            }

            QuestionResult incorrect = areas.FirstOrDefault(
                item => GetDecision(item) == QuestionDecision.Incorrect);
            double confidence = areas.Min(item =>
                Math.Max(0.0, Math.Min(1.0, item.Confidence)));
            aggregate.Confidence = confidence;

            if (incorrect != null)
            {
                aggregate.MarkKind = incorrect.MarkKind;
                aggregate.RecognitionNote =
                    "多空题中“" +
                    FormatAreaLabel(incorrect) +
                    "”检测到错误标记，整题判为错误。";
                aggregate.SetAutomaticDecision(QuestionDecision.Incorrect);
                return aggregate;
            }

            QuestionResult unresolved = areas.FirstOrDefault(
                item => GetDecision(item) == QuestionDecision.Unknown);
            if (unresolved != null)
            {
                aggregate.MarkKind = RedMarkKind.Unknown;
                aggregate.RecognitionNote =
                    "多空题中“" +
                    FormatAreaLabel(unresolved) +
                    "”结果不确定，整题等待复核。";
                aggregate.RequiresReview = true;
                aggregate.SetAutomaticDecision(QuestionDecision.Unknown);
                return aggregate;
            }

            QuestionResult positive = areas.FirstOrDefault(
                item =>
                    item.MarkKind == RedMarkKind.Tick ||
                    item.MarkKind == RedMarkKind.CorrectAnnotation);
            aggregate.MarkKind = positive == null
                ? RedMarkKind.None
                : positive.MarkKind;
            aggregate.RecognitionNote =
                "所有答案区域均未发现错误标记，整题判为正确。";
            aggregate.SetAutomaticDecision(QuestionDecision.Correct);
            return aggregate;
        }

        public static QuestionResult Reaggregate(
            QuestionRegion parent,
            IList<QuestionResult> areaResults,
            QuestionResult existingParent)
        {
            QuestionResult aggregate =
                Aggregate(parent, areaResults);
            if (existingParent == null)
            {
                return aggregate;
            }

            aggregate.CropImagePath =
                existingParent.CropImagePath;
            aggregate.WholeQuestionGuardDecision =
                existingParent.WholeQuestionGuardDecision;
            aggregate.WholeQuestionGuardConfidence =
                existingParent.WholeQuestionGuardConfidence;
            aggregate.WholeQuestionGuardMarkKind =
                existingParent.WholeQuestionGuardMarkKind;
            aggregate.WholeQuestionGuardRequiresReview =
                existingParent.WholeQuestionGuardRequiresReview;

            if (existingParent.WholeQuestionGuardDecision !=
                QuestionDecision.Unknown)
            {
                ApplyWholeQuestionGuard(
                    aggregate,
                    new ClassificationResult
                    {
                        Decision =
                            existingParent
                                .WholeQuestionGuardDecision,
                        IsCorrect =
                            existingParent
                                .WholeQuestionGuardDecision ==
                            QuestionDecision.Correct,
                        Confidence =
                            existingParent
                                .WholeQuestionGuardConfidence,
                        MarkKind =
                            existingParent
                                .WholeQuestionGuardMarkKind,
                        IsAnomaly =
                            existingParent
                                .WholeQuestionGuardRequiresReview
                    });
            }

            if (existingParent.WasManuallyCorrected)
            {
                aggregate.SetManualDecision(
                    existingParent.IsCorrect,
                    existingParent.ManualCorrectionNote);
                aggregate.OriginalIsCorrect =
                    existingParent.OriginalIsCorrect;
                aggregate.CorrectedUtc =
                    existingParent.CorrectedUtc;
            }
            return aggregate;
        }

        public static List<QuestionRegion> ExpandQuestions(
            IEnumerable<QuestionRegion> questions)
        {
            var result = new List<QuestionRegion>();
            foreach (QuestionRegion question in
                questions ?? Enumerable.Empty<QuestionRegion>())
            {
                if (question == null || !question.Enabled)
                {
                    continue;
                }
                result.Add(question);
                List<QuestionRegion> areas =
                    GetEnabledAnswerAreas(question);
                if (UsesAnswerAreas(question, areas))
                {
                    result.AddRange(areas);
                }
            }
            return result;
        }

        public static QuestionRegion FindRegion(
            IEnumerable<QuestionRegion> questions,
            string regionId)
        {
            if (String.IsNullOrWhiteSpace(regionId))
            {
                return null;
            }
            foreach (QuestionRegion question in
                questions ?? Enumerable.Empty<QuestionRegion>())
            {
                if (question == null)
                {
                    continue;
                }
                if (String.Equals(
                    question.Id,
                    regionId,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return question;
                }
                QuestionRegion area =
                    (question.AnswerAreas ??
                     new List<QuestionRegion>())
                    .FirstOrDefault(item =>
                        item != null &&
                        String.Equals(
                            item.Id,
                            regionId,
                            StringComparison.OrdinalIgnoreCase));
                if (area != null)
                {
                    return area;
                }
            }
            return null;
        }

        public static List<QuestionRegion> GetEnabledAnswerAreas(
            QuestionRegion question)
        {
            if (question == null)
            {
                return new List<QuestionRegion>();
            }
            List<QuestionRegion> areas =
                (question.AnswerAreas ??
                 new List<QuestionRegion>())
                .Where(item =>
                    item != null &&
                    item.Enabled &&
                    !item.Bounds.IsEmpty)
                .OrderBy(item => item.SortOrder)
                .ThenBy(item => item.Bounds.Y)
                .ThenBy(item => item.Bounds.X)
                .ToList();

            for (int index = 0; index < areas.Count; index++)
            {
                QuestionRegion area = areas[index];
                area.ParentQuestionId = question.Id;
                area.IsAnswerArea = true;
                area.EvaluationMode =
                    QuestionEvaluationMode.WholeQuestion;
                if (String.IsNullOrWhiteSpace(area.Number))
                {
                    area.Number =
                        question.Number + "-空" + (index + 1);
                }
                if (String.IsNullOrWhiteSpace(area.DisplayName))
                {
                    area.DisplayName =
                        "第" + question.Number +
                        "题-空" + (index + 1);
                }
            }
            return areas;
        }

        public static bool UsesAnswerAreas(
            QuestionRegion question,
            IList<QuestionRegion> answerAreas)
        {
            if (question == null)
            {
                return false;
            }
            int count = answerAreas == null
                ? 0
                : answerAreas.Count;
            if (question.EvaluationMode ==
                QuestionEvaluationMode.WholeQuestion)
            {
                return false;
            }
            if (question.EvaluationMode ==
                QuestionEvaluationMode.MultipleAnswerAreas)
            {
                return true;
            }
            return count >= 2;
        }

        private static QuestionDecision GetDecision(
            QuestionResult result)
        {
            if (result == null)
            {
                return QuestionDecision.Unknown;
            }
            if (result.WasManuallyCorrected || result.IsResolved)
            {
                return result.IsCorrect
                    ? QuestionDecision.Correct
                    : QuestionDecision.Incorrect;
            }
            return result.Decision;
        }

        private static ClassificationResult EvaluateWholeRegion(
            Bitmap alignedImage,
            QuestionRegion question,
            RedSuppressionMask suppressionMask,
            int tolerancePixels)
        {
            bool strict =
                question.EvaluationMode ==
                QuestionEvaluationMode.WholeQuestion;
            if (suppressionMask == null)
            {
                return strict
                    ? MarkClassifier.ClassifyStrictAnyError(
                        alignedImage,
                        question.Bounds)
                    : MarkClassifier.Classify(
                        alignedImage,
                        question.Bounds);
            }
            return strict
                ? MarkClassifier.ClassifyStrictAnyError(
                    alignedImage,
                    question.Bounds,
                    suppressionMask,
                    tolerancePixels)
                : MarkClassifier.Classify(
                    alignedImage,
                    question.Bounds,
                    suppressionMask,
                    tolerancePixels);
        }

        private static void ApplyWholeQuestionGuard(
            QuestionResult aggregate,
            ClassificationResult guard)
        {
            if (aggregate == null || guard == null)
            {
                return;
            }
            if (guard.Decision == QuestionDecision.Incorrect)
            {
                aggregate.MarkKind = guard.MarkKind;
                aggregate.Confidence = Math.Min(
                    aggregate.Confidence,
                    guard.Confidence);
                aggregate.RecognitionNote =
                    "答案区之间或题目其他位置检测到错误红笔标记；" +
                    "即使各空单独未发现错误，整题仍判为错误。";
                aggregate.RequiresReview =
                    aggregate.RequiresReview ||
                    guard.IsAnomaly;
                aggregate.SetAutomaticDecision(
                    QuestionDecision.Incorrect);
                return;
            }
            if (guard.Decision == QuestionDecision.Unknown &&
                GetDecision(aggregate) ==
                QuestionDecision.Correct)
            {
                aggregate.MarkKind = RedMarkKind.Unknown;
                aggregate.Confidence = Math.Min(
                    aggregate.Confidence,
                    guard.Confidence);
                aggregate.RecognitionNote =
                    "题目范围内还有不确定的红笔痕迹，需要复核。";
                aggregate.RequiresReview = true;
                aggregate.SetAutomaticDecision(
                    QuestionDecision.Unknown);
            }
        }

        private static string FormatAreaLabel(
            QuestionResult result)
        {
            return result == null ||
                   String.IsNullOrWhiteSpace(result.QuestionNumber)
                ? "某一空"
                : result.QuestionNumber;
        }
    }
}
