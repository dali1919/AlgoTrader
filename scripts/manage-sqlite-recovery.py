#!/usr/bin/env python3
"""Create offline backups, restore into a new directory, or preserve an incident package."""
import argparse
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import sqlite3
import sys
from sqlite_recovery import create_backup, restore_backup, capture_incident


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("backup", "incident"):
        command = commands.add_parser(name)
        command.add_argument("--configuration", type=Path, required=True, help="JSON with Databases and optional ContentRoots path maps")
        command.add_argument("--destination", type=Path, required=True)
        command.add_argument("--writers-stopped", action="store_true", required=True)
        if name == "incident":
            command.add_argument("--incident-id", required=True)
            command.add_argument("--notes", required=True, help="Observed symptoms, workload and available disk-health/log evidence")
    restore = commands.add_parser("restore")
    restore.add_argument("--backup", type=Path, required=True)
    restore.add_argument("--destination", type=Path, required=True)
    restore.add_argument("--rpo-seconds", type=float, required=True)
    restore.add_argument("--rto-seconds", type=float, required=True)
    args = parser.parse_args()
    try:
        if args.command == "restore":
            report = restore_backup(args.backup, args.destination, recovery_time=datetime.now(timezone.utc),
                                    maximum_data_loss=timedelta(seconds=args.rpo_seconds),
                                    maximum_restore_duration=timedelta(seconds=args.rto_seconds))
            print(json.dumps(report))
        else:
            configuration = json.loads(args.configuration.read_text())
            databases = configuration["Databases"]
            if args.command == "backup":
                report = create_backup(databases, args.destination, writers_stopped=args.writers_stopped,
                                       content_roots=configuration.get("ContentRoots"))
            else:
                report = capture_incident(databases, args.destination, incident_id=args.incident_id,
                                          notes=args.notes, writers_stopped=args.writers_stopped)
            print(json.dumps({"Destination": str(args.destination), "Kind": report["Kind"], "Databases": list(report["Databases"])}))
    except (ValueError, KeyError, OSError, sqlite3.Error, OverflowError) as error:
        print("Recovery operation rejected: " + str(error), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
