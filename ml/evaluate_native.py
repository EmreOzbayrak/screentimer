"""Evaluate the Windows model using the fixed, deduplicated real holdout."""
import csv
import json
import os
import re
import subprocess
from pathlib import Path

import numpy as np
from sklearn.compose import ColumnTransformer
from sklearn.feature_extraction.text import TfidfVectorizer
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import accuracy_score, classification_report
from sklearn.model_selection import train_test_split
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import OneHotEncoder

ROOT = Path(__file__).resolve().parent.parent
ARTIFACTS = ROOT / "artifacts" / "model-evaluation"
ARTIFACTS.mkdir(parents=True, exist_ok=True)


def key(row):
    row = dict(row)
    if row.get("csv_format") == "excel-safe-v1":
        for field in ("app", "domain", "title"):
            value = row[field]
            if len(value) > 1 and value[0] == "'" and (
                value[1] in "\t\r\n'" or value[1:].lstrip().startswith(("=", "+", "-", "@"))
            ):
                row[field] = value[1:]
    title = re.sub(r"\s+", " ", row["title"].strip()).casefold()
    title = re.sub(r"^\(\d+\)\s*", "", title)
    title = re.sub(r"\s*-\s*(google chrome|mozilla firefox|microsoft edge)\s*$", "", title).strip()
    return row["app"].strip().casefold(), row["domain"].strip().casefold(), title


with (ROOT / "exports" / "activity-category-reviewed-final.csv").open(
    encoding="utf-8-sig", newline=""
) as file:
    unique = {}
    for row in csv.DictReader(file):
        fields = key(row)
        label = row["reviewed_category"]
        if fields in unique and unique[fields]["reviewed_category"] != label:
            raise ValueError("Conflicting reviewed labels.")
        unique.setdefault(fields, dict(zip(
            ("app", "domain", "title", "reviewed_category"), (*fields, label)
        )))

training, test = train_test_split(
    list(unique.values()), test_size=0.2, random_state=42,
    stratify=[row["reviewed_category"] for row in unique.values()],
)
training_keys = {key(row) for row in training}
test_keys = {key(row) for row in test}
assert training_keys.isdisjoint(test_keys)

# The app always includes these public fictional starter examples.
source = (ROOT / "src" / "PersonalModel.cs").read_text(encoding="utf-8-sig")
starter_block = re.search(r"string\[\] lines\s*=\s*\{(.*?)\};", source, re.S).group(1)
starter = [
    dict(zip(("app", "domain", "title", "reviewed_category"), line.split("|")))
    for line in re.findall(r'"([^"]+)"', starter_block)
]
assert not test_keys.intersection(key(row) for row in starter)

for name, rows in (("train", training), ("test", test)):
    with (ARTIFACTS / f"{name}.csv").open("w", encoding="utf-8-sig", newline="") as file:
        writer = csv.DictWriter(file, fieldnames=["app", "domain", "title", "reviewed_category"])
        writer.writeheader()
        writer.writerows(rows)

framework = Path(os.environ["WINDIR"]) / "Microsoft.NET" / "Framework64" / "v4.0.30319"
evaluator = ROOT / "dist" / "ScreenTime.ModelEvaluation.exe"
subprocess.run([
    str(framework / "csc.exe"), "/nologo", f"/out:{evaluator}",
    f"/r:{ROOT / 'dist' / 'ScreenTime.exe'}",
    f"/r:{framework / 'System.Core.dll'}", str(ROOT / "ml" / "ModelEvaluation.cs"),
], check=True)
native_csv = ARTIFACTS / "native-predictions.csv"
subprocess.run([str(evaluator), str(ARTIFACTS / "train.csv"),
                str(ARTIFACTS / "test.csv"), str(native_csv)], check=True)
with native_csv.open(encoding="utf-8-sig", newline="") as file:
    native = list(csv.DictReader(file))
labels = [row["reviewed_category"] for row in test]
assert labels == [row["expected"] for row in native]
results = {}

for name, rows in (("Python, real training only", training),
                   ("Python, same starter + real training as Windows", starter + training)):
    model = make_pipeline(ColumnTransformer([
        ("app", OneHotEncoder(handle_unknown="ignore"), [0]),
        ("domain", OneHotEncoder(handle_unknown="ignore"), [1]),
        ("title", TfidfVectorizer(ngram_range=(1, 2), stop_words="english"), 2),
    ]), LogisticRegression(max_iter=1000, class_weight="balanced", random_state=42))
    model.fit(np.array([key(row) for row in rows], dtype=object),
              [row["reviewed_category"] for row in rows])
    predictions = model.predict(np.array([key(row) for row in test], dtype=object)).tolist()
    results[name] = {"accuracy": accuracy_score(labels, predictions), "predictions": predictions}

predictions = [row["predicted"] for row in native]
results["Windows automatic classifier"] = {
    "accuracy": accuracy_score(labels, predictions), "predictions": predictions,
    "report": classification_report(labels, predictions, zero_division=0, output_dict=True),
}
accepted = [row for row in native if row["model_prediction"] != "Uncertain"]
print(f"Real training examples: {len(training)}; held-out real examples: {len(test)}")
print(f"Windows starter examples: {len(starter)}; test overlap: 0")
for name, result in results.items():
    print(f"{name}: {result['accuracy']:.1%}")
print(f"Windows ML predictions with known features: {len(accepted)}/{len(test)}")
print(f"Low-confidence predictions marked for review: {sum(float(r['confidence']) < 0.35 for r in native)}")
if accepted:
    print("Accuracy among accepted ML predictions: "
          f"{accuracy_score([r['expected'] for r in accepted], [r['model_prediction'] for r in accepted]):.1%}")
print(classification_report(labels, predictions, zero_division=0))
(ARTIFACTS / "results.json").write_text(
    json.dumps(results, ensure_ascii=False, indent=2), encoding="utf-8"
)
