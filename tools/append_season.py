# Append a new schedule-only quarter without rewriting older verified snapshots.
import argparse
import json
from hashlib import sha256
from pathlib import Path
from build_season_catalog import FIRST_SEASON, SOURCE, quarter, quarter_name, rows_from, timestamp, write_json

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Official bangumi-data dist/data.json")
    parser.add_argument("--checked-at", required=True, help="ISO timestamp with time zone")
    parser.add_argument("--version", required=True, help="bangumi-data package version")
    args = parser.parse_args()
    checked = timestamp(args.checked_at)
    if checked is None:
        parser.error("Invalid timestamp")
    dest = Path(__file__).resolve().parents[1] / "assets" / "season-catalog"
    file = dest / "index.json"
    index = json.loads(file.read_text(encoding="utf8"))
    current = quarter(checked)
    key = quarter_name(current)
    if current <= FIRST_SEASON or quarter_name(current - 1) not in index["seasons"]:
        parser.error("Previous snapshot is required")
    if key in index["seasons"] or (dest / (key + ".json")).exists():
        parser.error("Quarter already exists")
    original = args.source.read_bytes()
    rows = next(rows_from(json.loads(original), current, current))[1]
    if not rows or not any(row.get("time_cst") for row in rows):
        parser.error("New quarter has no usable schedule")
    for row in rows:
        ident = str(row["id"])
        if (dest / "covers" / (ident + ".jpg")).exists() or ident in index["missing_covers"]:
            parser.error("Review overlapping IDs before extending snapshot")
        index["missing_covers"][ident] = "metadata_only"
    index.setdefault("metadata_only", []).append(key)
    index.setdefault("supplements", {})[key] = {
        "source": SOURCE, "version": args.version, "source_sha256": sha256(original).hexdigest(),
        "checked_at": args.checked_at,
    }
    index["seasons"][key] = len(rows)
    write_json(dest / (key + ".json"), {"q": key, "total": len(rows), "items": rows,
               "fetched_at": args.checked_at, "verified_at": None, "source": "bangumi-data"})
    write_json(file, index)
    print(key, len(rows), "entries, no third-party artwork added")

if __name__ == "__main__":
    main()
