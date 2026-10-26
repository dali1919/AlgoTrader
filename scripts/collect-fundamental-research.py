"""Retain official source bytes; monthly ALFRED snapshots deliberately lag releases.

No current FRED series is substituted when a requested vintage fails. Data remain
HistoricalReconstruction: capture timestamps are real and never backdated.
"""
import argparse
import concurrent.futures
import datetime as dt
import hashlib
import json
from pathlib import Path
import urllib.parse
import urllib.request
import time


def capture_jobs(start_year, end_year, observation_start="2008-01-01", include_corporate=True):
    first_observation = dt.date.fromisoformat(observation_start)
    if start_year > end_year or first_observation >= dt.date(start_year, 1, 1):
        raise ValueError("Observations must begin before the first requested vintage")
    jobs = []
    today = dt.date.today()
    for year in range(start_year, end_year + 1):
        for month in range(1, 13):
            vintage = dt.date(year, month, 1)
            if vintage > today:
                continue
            for series in ("FEDFUNDS", "CPIAUCSL", "UNRATE"):
                query = urllib.parse.urlencode({"id": series, "cosd": observation_start, "coed": vintage.isoformat(),
                                               "vintage_date": vintage.isoformat()})
                jobs.append((f"macro/{series}/{vintage}.csv", "https://alfred.stlouisfed.org/graph/alfredgraph.csv?" + query))
    if include_corporate:
        for issuer, cik in (("AAPL", "0000320193"), ("XOM", "0000034088")):
            jobs.append((f"sec/{issuer}.companyfacts.json", f"https://data.sec.gov/api/xbrl/companyfacts/CIK{cik}.json"))
    return jobs


def validate_capture(capture, raw, url):
    if capture['sha256'] != hashlib.sha256(raw).hexdigest() or capture.get('url') != url:
        raise ValueError("Retained bytes or requested source window changed")


def collect(destination, start_year, end_year, observation_start="2008-01-01", include_corporate=True):
    destination.mkdir(parents=True, exist_ok=True)
    jobs = capture_jobs(start_year, end_year, observation_start, include_corporate)

    def fetch(job):
        relative, url = job
        path = destination / relative
        metadata = path.with_suffix(path.suffix + ".capture.json")
        if path.exists() and metadata.exists():
            capture = json.loads(metadata.read_text())
            validate_capture(capture, path.read_bytes(), url)
            return capture
        request = urllib.request.Request(url, headers={"User-Agent": "AlgoTrader local academic research"})
        for attempt in range(3):
            try:
                with urllib.request.urlopen(request, timeout=60) as response:
                    raw = response.read(12 * 1024 * 1024 + 1)
                if len(raw) > 12 * 1024 * 1024 or not raw:
                    raise ValueError("Unexpected source size")
                text = raw.decode("utf-8-sig")
                if relative.endswith(".csv"):
                    vintage = Path(relative).stem.replace("-", "")
                    if not text.startswith("observation_date,") or vintage not in text.splitlines()[0].replace("-", ""):
                        raise ValueError("Source did not confirm the requested vintage")
                else:
                    json.loads(text)
                capture = {"path": relative, "url": url, "observedAt": dt.datetime.now(dt.timezone.utc).isoformat(),
                           "sha256": hashlib.sha256(raw).hexdigest(), "size": len(raw), "status": "Captured"}
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(raw)
                metadata.write_text(json.dumps(capture, indent=2))
                return capture
            except Exception as error:
                if attempt == 2:
                    return {"path": relative, "url": url, "status": "Failed", "error": str(error)}
                time.sleep(1 + attempt)

    results = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        for index, result in enumerate(pool.map(fetch, jobs), 1):
            results.append(result)
            if index % 30 == 0:
                print(f"Captured/attempted {index}/{len(jobs)}", flush=True)
    (destination / "manifest.json").write_text(json.dumps(results, indent=2))
    print(json.dumps({"total": len(results), "failed": sum(row["status"] != "Captured" for row in results)}), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("destination", type=Path)
    parser.add_argument("--start-year", type=int, default=2015)
    parser.add_argument("--end-year", type=int, default=2026)
    parser.add_argument("--observation-start", default="2008-01-01")
    parser.add_argument("--macro-only", action="store_true")
    arguments = parser.parse_args()
    collect(arguments.destination, arguments.start_year, arguments.end_year, arguments.observation_start, not arguments.macro_only)
