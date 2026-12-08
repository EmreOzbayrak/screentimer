using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace ScreenTime
{
    public sealed class CategoryPrediction
    {
        public string Category;
        public double Confidence;
    }

    [DataContract]
    public sealed class TrainingReview
    {
        [DataMember]
        public string App,
            Domain,
            Title,
            Label,
            EditedDay;

        [DataMember]
        public long Revision;

        [DataMember]
        public bool Relabeled;

        [DataMember(EmitDefaultValue = false)]
        public string[] Context;

        public static TrainingReview ForActivity(State state, Activity row, string label)
        {
            var review = From(row.App, row.Domain, row.Title, label);
            var features = new List<string>();
            if (row.HourPlusOne > 0)
                features.Add("time:" + ((row.HourPlusOne - 1) / 6));
            if (!Logic.IsBrowser(row.App))
            {
                var usage = state.Resources.LastOrDefault(r =>
                    r.App == row.App && r.Day == row.Day
                );
                if (usage != null)
                {
                    foreach (var name in new[] { "Cpu", "Gpu", "PrivateRam" })
                    {
                        var metric = usage.Metric(name);
                        if (metric.Seconds < 5)
                            continue;
                        double low = name == "PrivateRam" ? 512 : 5;
                        double high = name == "PrivateRam" ? 2048 : 30;
                        features.Add(
                            name
                                + (
                                    metric.Average < low ? ":low"
                                    : metric.Average < high ? ":medium"
                                    : ":high"
                                )
                        );
                    }
                }
            }
            review.Context = features.ToArray();
            return review;
        }

        private static readonly Regex Spaces = new Regex(@"\s+");
        private static readonly Regex Counter = new Regex(@"^\(\d+\)\s*");
        private static readonly Regex Browser = new Regex(
            @"\s*-\s*(google chrome|mozilla firefox|microsoft edge)\s*$"
        );

        public static TrainingReview From(string app, string domain, string title, string label)
        {
            string clean = Spaces.Replace((title ?? "").Trim().ToLowerInvariant(), " ");
            return new TrainingReview
            {
                App = (app ?? "").Trim().ToLowerInvariant(),
                Domain = (domain ?? "").Trim().ToLowerInvariant(),
                Title = Browser.Replace(Counter.Replace(clean, ""), "").Trim(),
                Label = label,
            };
        }

        public string Key
        {
            get { return App.Length + ":" + App + Domain.Length + ":" + Domain + Title; }
        }
    }

    // Sparse multinomial logistic regression with balanced classes and L2 regularization.
    [DataContract]
    public sealed class PersonalModel
    {
        [DataMember]
        private Dictionary<string, double> idf = new Dictionary<string, double>();

        [DataMember]
        private Dictionary<string, int> vocabulary = new Dictionary<string, int>();

        [DataMember]
        private double[][] weights;

        [DataMember]
        private double[] bias;

        [DataMember(EmitDefaultValue = false)]
        private Dictionary<string, string> wordHints;
        private static readonly Regex Words = new Regex(@"\b\w\w+\b");
        private static readonly HashSet<string> Stop = new HashSet<string>(
            "a an and are as at be by for from how in is it of on or that the this to with".Split(
                ' '
            )
        );

        private static Dictionary<string, double> Terms(string title)
        {
            var counts = new Dictionary<string, double>();
            string previous = null;
            foreach (Match match in Words.Matches(title))
            {
                string word = match.Value;
                if (Stop.Contains(word))
                    continue;
                Increment(counts, word);
                if (previous != null)
                    Increment(counts, previous + " " + word);
                previous = word;
            }
            return counts;
        }

        private static void Increment(Dictionary<string, double> counts, string term)
        {
            double count;
            counts.TryGetValue(term, out count);
            counts[term] = count + 1;
        }

        private Dictionary<int, double> Encode(TrainingReview row, bool fitting)
        {
            var vector = new Dictionary<int, double>();
            Add(vector, "app:" + row.App, 1, fitting);
            Add(vector, "domain:" + row.Domain, 1, fitting);
            foreach (string label in CategoryWordHints.Matches(wordHints, row.Title))
                Add(vector, "word-hint:" + label, 0.6, fitting);
            if (row.Context != null)
                foreach (string feature in row.Context)
                    Add(vector, "context:" + feature, 0.35, fitting);
            var terms = Terms(row.Title);
            var known = terms.Keys.Where(idf.ContainsKey).ToArray();
            double norm = 0;
            foreach (string term in known)
            {
                terms[term] *= idf[term];
                norm += terms[term] * terms[term];
            }
            norm = Math.Sqrt(norm);
            foreach (string term in known)
                Add(vector, "title:" + term, terms[term] / norm, fitting);
            return vector;
        }

        private void Add(Dictionary<int, double> vector, string feature, double value, bool fitting)
        {
            int index;
            if (!vocabulary.TryGetValue(feature, out index))
            {
                if (!fitting)
                    return;
                index = vocabulary.Count;
                vocabulary.Add(feature, index);
            }
            vector[index] = value;
        }

        private double[] Scores(Dictionary<int, double> features)
        {
            var result = (double[])bias.Clone();
            foreach (var pair in features)
                for (int c = 0; c < result.Length; c++)
                    result[c] += weights[c][pair.Key] * pair.Value;
            return result;
        }

        public string Predict(TrainingReview row)
        {
            var prediction = PredictDetails(row);
            return prediction == null ? null : prediction.Category;
        }

        public CategoryPrediction PredictDetails(TrainingReview row)
        {
            var features = Encode(row, false);
            if (features.Count == 0)
                return null;
            var scores = Scores(features);
            double best = scores.Max();
            double probability = 1.0 / scores.Sum(score => Math.Exp(score - best));
            return new CategoryPrediction
            {
                Category = Logic.Categories[Array.IndexOf(scores, best)],
                Confidence = probability,
            };
        }

        public static PersonalModel Fit(
            IEnumerable<TrainingReview> personal,
            Dictionary<string, string> hints = null
        )
        {
            var rows = new Dictionary<string, TrainingReview>();
            foreach (var row in Starter().Concat(personal))
                rows[row.Key] = row;
            var examples = rows.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
            var model = new PersonalModel { wordHints = CategoryWordHints.Clean(hints) };
            foreach (var row in examples)
            foreach (var term in Terms(row.Title).Keys)
                Increment(model.idf, term);
            foreach (var term in model.idf.Keys.ToArray())
                model.idf[term] = 1 + Math.Log((1.0 + examples.Length) / (1 + model.idf[term]));
            var inputs = examples.Select(row => model.Encode(row, true)).ToArray();
            int[] labels = examples.Select(r => Array.IndexOf(Logic.Categories, r.Label)).ToArray();
            int classes = Logic.Categories.Length;
            int size = model.vocabulary.Count;
            var counts = labels.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
            model.bias = new double[classes];
            model.weights = Enumerable.Range(0, classes).Select(c => new double[size]).ToArray();
            // Batch gradient of mean balanced cross-entropy, C=1. Context contributes at most 0.49 to squared norm.
            for (int epoch = 0; epoch < 10000; epoch++)
            {
                var grad = model.weights.Select(w => (double[])w.Clone()).ToArray();
                var intercept = new double[classes];
                for (int i = 0; i < inputs.Length; i++)
                {
                    var scores = model.Scores(inputs[i]);
                    double max = scores.Max(),
                        total = 0;
                    for (int c = 0; c < classes; c++)
                        total += scores[c] = Math.Exp(scores[c] - max);
                    double balance = (double)examples.Length / (counts.Count * counts[labels[i]]);
                    for (int c = 0; c < classes; c++)
                    {
                        double error = balance * (scores[c] / total - (labels[i] == c ? 1 : 0));
                        intercept[c] += error;
                        foreach (var term in inputs[i])
                            grad[c][term.Key] += error * term.Value;
                    }
                }
                double step = 0.8 / examples.Length;
                double maxGradient = 0;
                for (int c = 0; c < classes; c++)
                {
                    maxGradient = Math.Max(maxGradient, Math.Abs(intercept[c]));
                    model.bias[c] -= step * intercept[c];
                    for (int j = 0; j < size; j++)
                    {
                        maxGradient = Math.Max(maxGradient, Math.Abs(grad[c][j]));
                        model.weights[c][j] -= step * grad[c][j];
                    }
                }
                if (maxGradient / examples.Length < 0.00001)
                    break;
            }
            return model;
        }

        internal static IEnumerable<TrainingReview> Starter()
        {
            string[] lines =
            {
                "chrome|youtube.com|Linear algebra lecture|Education",
                "firefox|school.example|Calculus homework|Education",
                "msedge|google.com|Biology exam revision|Education",
                "reader||Study notes chemistry|Education",
                "chrome|youtube.com|Comedy highlights|Fun",
                "firefox|youtube.com|Live music concert|Fun",
                "msedge|google.com|Movie showtimes|Fun",
                "game||Adventure game|Fun",
                "chrome|github.com|Project pull request|Work",
                "code||Implement project feature|Work",
                "chrome|google.com|Job application|Work",
                "spreadsheet||Quarterly budget report|Work",
                "chrome|instagram.com|Friends messages|Social",
                "telegram||Group chat|Social",
                "msedge|chat.example|Family conversation|Social",
                "messenger||Friends online|Social",
                "explorer||Downloads|Other",
                "taskmgr||Task Manager|Other",
                "chrome|google.com|Train timetable|Other",
                "settings||Display settings|Other",
            };
            foreach (string line in lines)
            {
                string[] parts = line.Split('|');
                yield return TrainingReview.From(parts[0], parts[1], parts[2], parts[3]);
            }
        }
    }
}
