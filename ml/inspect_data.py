import csv
import re
import sys
import numpy as np
from sklearn.base import clone
from sklearn.compose import ColumnTransformer
from sklearn.preprocessing import OneHotEncoder
from sklearn.model_selection import train_test_split
from sklearn.feature_extraction.text import TfidfVectorizer
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import classification_report
from sklearn.pipeline import make_pipeline
from collections import Counter
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

project_folder = Path(__file__).resolve().parent.parent
export_folder = project_folder / "exports"


def read_csv(filename):
    path = export_folder / filename

    with path.open(encoding="utf-8-sig", newline="") as file:
        rows = list(csv.DictReader(file))
    for row in rows:
        if row.get("csv_format") == "excel-safe-v1":
            for field in ("app", "domain", "title"):
                value = row[field]
                if len(value) > 1 and value[0] == "'" and (
                    value[1] in "\t\r\n'" or value[1:].lstrip().startswith(("=", "+", "-", "@"))
                ):
                    row[field] = value[1:]
    return rows


real_logs = read_csv("activity-category-reviewed-final.csv")
synthetic_logs = read_csv("synthetic-education.csv")

print(f"Real log rows: {len(real_logs)}")
print(f"Synthetic rows: {len(synthetic_logs)}")

print("\nCategories in real logs:")
real_counts = Counter(row["reviewed_category"] for row in real_logs)

for category, count in sorted(real_counts.items()):
    print(f"  {category}: {count}")

print("\nCategories in synthetic examples:")
synthetic_counts = Counter(
    row["reviewed_category"] for row in synthetic_logs
)

for category, count in sorted(synthetic_counts.items()):
    print(f"  {category}: {count}")


def activity_key(row):
    app = row["app"].strip().casefold()
    domain = row["domain"].strip().casefold()
    title = re.sub(r"\s+", " ", row["title"].strip()).casefold()
    # igoners notif
    title = re.sub(r"^\(\d+\)\s*", "", title)

    title = re.sub(
        r"\s*-\s*(google chrome|mozilla firefox|microsoft edge)\s*$",
        "",
        title,
    ).strip()

    return app, domain, title

unique_examples = {}

for row in real_logs:
    key = activity_key(row)
    if key in unique_examples:
        previous = unique_examples[key]

        if previous["reviewed_category"] != row["reviewed_category"]:
            raise ValueError(
                f"Conflicting labels for {key}: "
                f"{previous['reviewed_category']} and "
                f"{row['reviewed_category']}"
            )
    else:
        unique_examples[key] = row


real_examples = list(unique_examples.values())

print(f"\nDistinct real examples: {len(real_examples)}")
print(f"Repeated rows: {len(real_logs) - len(real_examples)}")

print("\nCategories after removing repeats:")
unique_counts = Counter(
    row["reviewed_category"] for row in real_examples
)

for category, count in sorted(unique_counts.items()):
    print(f"  {category}: {count}")

training_examples, test_examples = train_test_split(
    real_examples,
    test_size=0.20,
    random_state=42,
    stratify=[
        row["reviewed_category"]
        for row in real_examples
    ],
)

training_keys = {activity_key(row) for row in training_examples}
test_keys = {activity_key(row) for row in test_examples}

assert training_keys.isdisjoint(test_keys)

print(f"\nReal training examples: {len(training_examples)}")
print(f"Real test examples: {len(test_examples)}")

print("\nCategories in the test set:")
test_counts = Counter(
    row["reviewed_category"] for row in test_examples
)

for category, count in sorted(test_counts.items()):
    print(f"  {category}: {count}")


training_fields = np.array(
    [activity_key(row) for row in training_examples], dtype=object
)
training_labels = [
    row["reviewed_category"] for row in training_examples
]

test_fields = np.array(
    [activity_key(row) for row in test_examples], dtype=object
)
test_labels = [
    row["reviewed_category"] for row in test_examples
]

field_encoder = ColumnTransformer([
    ("app", OneHotEncoder(handle_unknown="ignore"), [0]),
    ("domain", OneHotEncoder(handle_unknown="ignore"), [1]),
    ("title", TfidfVectorizer(
        ngram_range=(1, 2),
        stop_words="english",
    ), 2),
])

model = make_pipeline(
    field_encoder,
    LogisticRegression(
        max_iter=1000,
        class_weight="balanced",
        random_state=42,
    ),
)

model.fit(training_fields, training_labels)

predictions = model.predict(test_fields)

print("\nResults on real test examples:")
print(classification_report(
    test_labels,
    predictions,
    zero_division=0,
))

print("\nIncorrect predictions:")

for row, actual, predicted in zip(
    test_examples, test_labels, predictions
):
    if actual != predicted:
        print(f"\nApp: {row['app']}")
        print(f"Domain: {row['domain']}")
        print(f"Title: {row['title']}")
        print(f"Your label: {actual}")
        print(f"Model predicted: {predicted}")


encoder = model.named_steps["columntransformer"]
classifier = model.named_steps["logisticregression"]

features = encoder.get_feature_names_out(["app", "domain", "title"])

assert not any("domain title" in feature for feature in features)
assert not any(feature == "title__the" for feature in features)
if any(row["domain"].casefold() == "x.com" for row in training_examples):
    assert "domain__domain_x.com" in features

for category_index, category in enumerate(classifier.classes_):
    weights = classifier.coef_[category_index]
    top_indices = weights.argsort()[-15:][::-1]

    print(f"\nStrongest features for {category}:")

    for index in top_indices:
        print(f"  {features[index]}: {weights[index]:.3f}")


# Prepare the combined training set, keeping the real test set separate.
dataset = []
for row in training_examples:
    app, domain, title = activity_key(row)
    dataset.append({
        "app": app,
        "domain": domain,
        "title": title,
        "reviewed_category": row["reviewed_category"],
        "label_source": "real_reviewed",
    })

real_keys = set(unique_examples)
synthetic_keys = {}
allowed_labels = {"Work", "Education", "Fun", "Social", "Other"}
skipped_synthetic = 0
for row in synthetic_logs:
    key = activity_key(row)
    label = row["reviewed_category"]
    if label not in allowed_labels:
        raise ValueError("Synthetic example has an invalid category.")
    if key in real_keys:
        if unique_examples[key]["reviewed_category"] != label:
            raise ValueError("Synthetic example contradicts a real reviewed label.")
        skipped_synthetic += 1
        continue
    if key in synthetic_keys:
        if synthetic_keys[key] != label:
            raise ValueError("Conflicting labels among synthetic examples.")
        skipped_synthetic += 1
        continue
    synthetic_keys[key] = label
    app, domain, title = key
    dataset.append({
        "app": app,
        "domain": domain,
        "title": title,
        "reviewed_category": label,
        "label_source": "synthetic",
    })

assert not test_keys.intersection(activity_key(row) for row in dataset)
dataset_path = export_folder / "training-examples.csv"
with dataset_path.open("w", encoding="utf-8-sig", newline="") as file:
    writer = csv.DictWriter(
        file,
        fieldnames=["app", "domain", "title", "reviewed_category", "label_source"],
    )
    writer.writeheader()
    writer.writerows(dataset)

print(f"\nPrepared training dataset: {len(dataset)} examples")
print(f"Synthetic duplicates skipped: {skipped_synthetic}")
print("The results above use real training examples only.")
print("Training dataset category counts:")
for category, count in sorted(Counter(
    row["reviewed_category"] for row in dataset
).items()):
    print(f"  {category}: {count}")

augmented_model = clone(model)
augmented_fields = np.array([
    (row["app"], row["domain"], row["title"]) for row in dataset
], dtype=object)
augmented_model.fit(augmented_fields, [row["reviewed_category"] for row in dataset])
augmented_predictions = augmented_model.predict(test_fields)

print("\nReal + synthetic training, evaluated on the same real test examples:")
print(classification_report(test_labels, augmented_predictions, zero_division=0))
print(f"Correct with real training only: {sum(predictions == test_labels)}/{len(test_labels)}")
print(f"Correct with synthetic examples added: {sum(augmented_predictions == test_labels)}/{len(test_labels)}")
print(f"Changed predictions: {sum(predictions != augmented_predictions)}")
for row, before, after in zip(test_examples, predictions, augmented_predictions):
    if before != after:
        print(f"  {row['app']} | {row['domain']} | {row['title']}")
        print(f"    {before} -> {after} (reviewed: {row['reviewed_category']})")
