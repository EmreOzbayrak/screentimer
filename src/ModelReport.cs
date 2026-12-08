using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ScreenTime
{
    [DataContract]
    public sealed class ModelReport
    {
        [DataMember]
        public DateTime At;

        [DataMember]
        public int Examples,
            Tested,
            Correct,
            IncumbentCorrect;

        [DataMember]
        public bool Compared;

        [DataMember]
        public int[] Actual = new int[5],
            Predicted = new int[5],
            Hits = new int[5];
        public bool Regressed
        {
            get { return Compared && Correct < IncumbentCorrect; }
        }

        public string Summary()
        {
            if (Tested == 0)
                return "Comparison needs at least 10 new, distinct labels.";
            return "Validation "
                + ((double)Correct / Tested).ToString("P1")
                + " on "
                + Tested
                + " examples"
                + (
                    Compared ? " · prior " + ((double)IncumbentCorrect / Tested).ToString("P1") : ""
                );
        }

        public string Metrics(int i)
        {
            double precision = Predicted[i] == 0 ? 0 : (double)Hits[i] / Predicted[i];
            double recall = Actual[i] == 0 ? 0 : (double)Hits[i] / Actual[i];
            double f1 = precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall);
            return String.Format(
                "{0:P0}   /   {1:P0}   /   {2:P0}   ·   {3}",
                precision,
                recall,
                f1,
                Actual[i]
            );
        }

        private static IEnumerable<TrainingReview> Eligible(IEnumerable<TrainingReview> rows)
        {
            var starter = new HashSet<string>(PersonalModel.Starter().Select(r => r.Key));
            return rows.Where(r => !starter.Contains(r.Key));
        }

        private void Score(PersonalModel model, TrainingReview row)
        {
            int actual = Array.IndexOf(Logic.Categories, row.Label);
            int predicted = Array.IndexOf(Logic.Categories, model.Predict(row));
            Tested++;
            Actual[actual]++;
            if (predicted >= 0)
                Predicted[predicted]++;
            if (actual == predicted)
            {
                Hits[actual]++;
                Correct++;
            }
        }

        public static ModelReport CheckPending(
            IEnumerable<TrainingReview> reviews,
            PersonalModel model,
            long revision
        )
        {
            var report = new ModelReport();
            if (model != null)
                foreach (
                    var row in Eligible(reviews).Where(r => r.Revision > revision && !r.Relabeled)
                )
                    report.Score(model, row);
            return report;
        }

        public static ModelReport CrossValidate(
            IEnumerable<TrainingReview> reviews,
            Dictionary<string, string> hints = null
        )
        {
            // State.Reviews already holds one entry per normalized activity. Keep each in one fold.
            var rows = Eligible(reviews).OrderBy(r => r.Revision).ToArray();
            var report = new ModelReport();
            if (rows.Length < 5)
                return report;
            var random = new Random(42);
            var folds = Enumerable.Range(0, 5).Select(i => new List<TrainingReview>()).ToArray();
            int index = 0;
            foreach (var group in rows.GroupBy(r => r.Label))
            foreach (var row in group.OrderBy(r => random.Next()))
                folds[index++ % folds.Length].Add(row);
            foreach (var fold in folds)
            {
                var model = PersonalModel.Fit(rows.Except(fold), hints);
                foreach (var row in fold)
                    report.Score(model, row);
            }
            return report;
        }

        public static Tuple<PersonalModel, ModelReport> Train(
            TrainingReview[] rows,
            PersonalModel current,
            long revision,
            Dictionary<string, string> hints = null
        )
        {
            var report = new ModelReport { At = DateTime.Now, Examples = rows.Length };
            var fresh = Eligible(rows)
                .Where(r => r.Revision > revision && !r.Relabeled)
                .OrderByDescending(r => r.Revision)
                .ToArray();
            if (fresh.Length >= 10)
            {
                // Validate on newest unseen reviews. Refit on all reviews only after scoring.
                var test = fresh.Take(Math.Max(5, fresh.Length / 5)).ToArray();
                var candidate = PersonalModel.Fit(rows.Except(test), hints);
                report.Compared = current != null;
                foreach (var row in test)
                {
                    report.Score(candidate, row);
                    if (current != null && current.Predict(row) == row.Label)
                        report.IncumbentCorrect++;
                }
            }
            return Tuple.Create(PersonalModel.Fit(rows, hints), report);
        }
    }
}
