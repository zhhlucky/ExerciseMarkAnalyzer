using ExerciseMarkAnalyzer.Core;
using System;
using System.ComponentModel;

namespace ExerciseMarkAnalyzer.UI
{
    internal sealed class StudentListRow : INotifyPropertyChanged
    {
        private readonly StudentPage page;
        private readonly int number;

        public StudentListRow(StudentPage page, int number)
        {
            this.page = page;
            this.number = number;
        }

        public StudentPage Page { get { return page; } }

        public int Number { get { return number; } }

        public string Name
        {
            get { return page.StudentName; }
            set
            {
                var next = string.IsNullOrWhiteSpace(value)
                    ? "学生" + number
                    : value.Trim();
                if (string.Equals(page.StudentName, next, StringComparison.Ordinal))
                    return;
                page.StudentName = next;
                Raise("Name");
            }
        }

        public string Status
        {
            get
            {
                switch (page.Status)
                {
                    case PageProcessingStatus.Processing:
                        return "识别中";
                    case PageProcessingStatus.Completed:
                        return "已完成";
                    case PageProcessingStatus.Failed:
                        return "异常";
                    case PageProcessingStatus.Cancelled:
                        return "已取消";
                    default:
                        return "待识别";
                }
            }
        }

        public void Refresh()
        {
            Raise("Name");
            Raise("Status");
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    internal sealed class QuestionSummaryRow
    {
        public QuestionSummaryRow(QuestionSummary summary)
        {
            Summary = summary;
        }

        public QuestionSummary Summary { get; private set; }
        public string QuestionId { get { return Summary.QuestionId; } }
        public string QuestionLabel
        {
            get
            {
                return string.IsNullOrWhiteSpace(Summary.DisplayName)
                    ? "第" + Summary.QuestionNumber + "题"
                    : Summary.DisplayName;
            }
        }
        public int CorrectCount { get { return Summary.CorrectCount; } }
        public int IncorrectCount { get { return Summary.IncorrectCount; } }
        public string AccuracyText { get { return FormatRate(Summary.CorrectRate); } }
        public string ErrorRateText { get { return FormatRate(Summary.ErrorRate); } }

        internal static string FormatRate(double value)
        {
            return (value * 100.0).ToString("0.#") + "%";
        }
    }

    internal sealed class StudentSummaryRow
    {
        public StudentSummaryRow(StudentSummary summary)
        {
            Summary = summary;
        }

        public StudentSummary Summary { get; private set; }
        public string StudentName { get { return Summary.StudentName; } }
        public int CorrectCount { get { return Summary.CorrectCount; } }
        public int IncorrectCount { get { return Summary.IncorrectCount; } }
        public string AccuracyText
        {
            get { return QuestionSummaryRow.FormatRate(Summary.CorrectRate); }
        }
    }

    internal sealed class TopQuestionRow
    {
        public TopQuestionRow(QuestionSummary summary, int rank)
        {
            Summary = summary;
            Rank = rank;
        }

        public QuestionSummary Summary { get; private set; }
        public int Rank { get; private set; }
        public string QuestionLabel
        {
            get
            {
                return string.IsNullOrWhiteSpace(Summary.DisplayName)
                    ? "第" + Summary.QuestionNumber + "题"
                    : Summary.DisplayName;
            }
        }
        public int IncorrectCount { get { return Summary.IncorrectCount; } }
        public string ErrorRateText
        {
            get { return QuestionSummaryRow.FormatRate(Summary.ErrorRate); }
        }
    }

    internal sealed class AnomalyRow
    {
        public AnomalyRow(AnomalyRecord anomaly)
        {
            Anomaly = anomaly;
        }

        public AnomalyRecord Anomaly { get; private set; }
        public string StudentName { get { return Anomaly.StudentName; } }
        public string QuestionLabel
        {
            get
            {
                return string.IsNullOrWhiteSpace(Anomaly.QuestionNumber)
                    ? "—"
                    : "第" + Anomaly.QuestionNumber + "题";
            }
        }
        public string Reason { get { return Anomaly.Message; } }
        public string ConfidenceText
        {
            get { return (Anomaly.Confidence * 100.0).ToString("0") + "%"; }
        }
    }

    internal sealed class GalleryTag
    {
        public StudentPage Student { get; set; }
        public QuestionResult Result { get; set; }
        public QuestionRegion Region { get; set; }
    }
}
