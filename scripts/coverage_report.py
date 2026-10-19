"""Merge Cobertura reports by repository source path, excluding test code."""
from collections import defaultdict
from pathlib import Path, PurePosixPath
import xml.etree.ElementTree as ET


def merge_production_coverage(reports, repository):
    repository = Path(repository).resolve()
    sources = [path.relative_to(repository).as_posix() for path in (repository / "src").rglob("*.cs")
               if not {"obj", "bin"}.intersection(path.parts)]
    test_sources = [path.relative_to(repository).as_posix() for path in (repository / "tests").rglob("*.cs")
                    if not {"obj", "bin"}.intersection(path.parts)]
    line_hits = {}
    for report in reports:
        root = ET.parse(report).getroot()
        roots = [node.text or "" for node in root.findall("./sources/source")]
        for source_class in root.findall(".//class"):
            filename = source_class.attrib.get("filename", "").replace("\\", "/")
            candidates = [filename] + [root.replace("\\", "/").rstrip("/") + "/" + filename
                                       for root in roots]
            matches = {path for path in sources for candidate in candidates
                       if candidate == path or candidate.endswith("/" + path)}
            if not matches:
                matches = {path for path in sources if path.endswith("/" + filename)}
            if not matches and any(candidate == path or candidate.endswith("/" + path)
                                   for path in test_sources for candidate in candidates):
                continue
            if len(matches) != 1:
                raise ValueError(f"Cannot resolve production coverage path: {filename} in {report}")
            path = matches.pop()
            for line in source_class.findall("./lines/line"):
                key = (path, line.attrib["number"])
                line_hits[key] = max(line_hits.get(key, 0), int(line.attrib.get("hits", "0")))

    expected_projects = {path.parent.name for path in (repository / "src").glob("*/*.csproj")}
    actual_projects = {PurePosixPath(path).parts[1] for path, _ in line_hits}
    missing = expected_projects - actual_projects
    if missing:
        raise ValueError("Production projects missing from coverage: " + ", ".join(sorted(missing)))
    return line_hits


def file_coverage(line_hits):
    totals = defaultdict(lambda: [0, 0])
    for (path, _), hits in line_hits.items():
        totals[path][0] += hits > 0
        totals[path][1] += 1
    return dict(totals)
