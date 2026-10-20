"""Summarize a probe report without introducing timing-based test thresholds."""
import argparse
import json
import statistics
from collections import defaultdict
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("report", type=Path)
args = parser.parse_args()
report = json.loads(args.report.read_text(encoding="utf-8"))
groups = defaultdict(list)
for sample in report["Samples"]:
    key = tuple(sample[field] for field in ("Scenario", "Slips", "Buckets", "View", "Phase"))
    groups[key].append(sample)

lines = [
    "# Board and Compose load probe",
    "",
    f"{report['Backend']}; {report['Configuration']}; {report['Runtime']}; {report['OS']}.",
    "",
    "Times are medians of the recorded samples. Allocations cover the UI thread,",
    "and decoded bitmap bytes are estimates. These are workload measurements,",
    "not cross-machine pass/fail thresholds or retained-memory measurements.",
    "",
    "| Scenario | Slips | Buckets | View | Phase | n | Median ms | Min–max ms | UI allocated MiB | Reads | Decodes | Realized rows | Checkboxes | Bitmap MiB | Preview characters |",
    "| --- | ---: | ---: | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |",
]
for key, samples in groups.items():
    def median(field):
        return statistics.median(sample[field] for sample in samples)

    times = [sample["Milliseconds"] for sample in samples]
    cells = [*map(str, key), str(len(samples)), f"{statistics.median(times):.1f}",
             f"{min(times):.1f}–{max(times):.1f}", f"{median('UIAllocatedBytes') / 1048576:.1f}",
             f"{median('ImageReads'):g}", f"{median('ImageDecodes'):g}", f"{median('RealizedRows'):g}",
             f"{median('CheckBoxes'):g}", f"{median('EstimatedBitmapBytes') / 1048576:.1f}", f"{median('PreviewChars'):g}"]
    lines.append("| " + " | ".join(cells) + " |")

path = args.report.with_suffix(".summary.md")
path.write_text("\n".join(lines) + "\n", encoding="utf-8")
print(f"Wrote {len(groups)} phase groups to {path.resolve()}")
