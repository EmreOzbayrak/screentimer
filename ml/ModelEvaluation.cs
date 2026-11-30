using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ScreenTime;

class ModelEvaluation
{
    static int Main(string[] args)
    {
        var examples = ReviewImport.Read(args[0]);
        var model = PersonalModel.Fit(examples);
        var state = new State { Model = model };
        using (var output = new StreamWriter(args[2], false, new UTF8Encoding(true)))
        {
            output.WriteLine("expected,predicted,model_prediction,raw_prediction,confidence");
            foreach (var row in ReviewImport.Read(args[1]))
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var features = (Dictionary<int, double>)typeof(PersonalModel).GetMethod("Encode", flags).Invoke(model, new object[] { row, false });
                var scores = (double[])typeof(PersonalModel).GetMethod("Scores", flags).Invoke(model, new object[] { features });
                double best = scores.Max();
                string raw = features.Count == 0 ? "" : Logic.Categories[Array.IndexOf(scores, best)];
                output.WriteLine(row.Label + "," + Logic.Classify(state, row.App, row.Title, row.Domain)
                    + "," + (model.Predict(row) ?? "Uncertain") + "," + raw + ","
                    + (1.0 / scores.Sum(s => Math.Exp(s - best))).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return 0;
    }
}
