#!/usr/bin/env python3
"""Offline, native gameplay-window PresentMon analysis; Python 3.10+, stdlib only."""
import argparse
import csv
import io
import json
import math
import re
import statistics
import sys
import zipfile
from datetime import datetime
from pathlib import Path, PurePosixPath


def require(condition, message):
    if not condition:
        raise ValueError(message)


class Artifacts:
    def __init__(self, path):
        self.archive = zipfile.ZipFile(path) if path.is_file() else None
        if self.archive:
            names = self.archive.namelist()
            require(len(names) == len(set(names)), 'Duplicate ZIP entries')
            manifests = [n for n in names if n.endswith('/series.json')]
            require(len(manifests) == 1, 'ZIP must contain exactly one series.json')
            self.series = PurePosixPath(manifests[0]).parent
        else:
            self.series = path
            require((path / 'series.json').is_file(), 'Specify the series directory or its ZIP')

    def raw(self, path):
        return self.archive.read(str(path)) if self.archive else path.read_bytes()

    def text(self, path):
        return self.raw(path).decode('utf-8-sig')

    def console_text(self, path):
        data = self.raw(path)
        return data.decode('utf-16' if data.startswith((b'\xff\xfe', b'\xfe\xff')) else 'utf-8-sig')

    def json(self, path):
        return json.loads(self.text(path))

    def rows(self, path):
        return list(csv.DictReader(io.StringIO(self.text(path))))

    def close(self):
        if self.archive:
            self.archive.close()


def utc(value):
    result = datetime.fromisoformat(value.replace('Z', '+00:00'))
    require(result.tzinfo is not None, 'Timestamp lacks UTC offset')
    return result


def percentile(sorted_values, p):
    # Linear interpolation (R type 7 / NumPy default).
    index = (len(sorted_values) - 1) * p
    lo = math.floor(index)
    return sorted_values[lo] + (sorted_values[math.ceil(index)] - sorted_values[lo]) * (index - lo)


def metrics(values):
    require(len(values) >= 100, 'Too few Present intervals')
    ordered = sorted(values)
    worst = ordered[-math.ceil(len(ordered) * .01):]
    return dict(intervals=len(values), mean_fps=1000 / statistics.mean(values),
                p50_ms=percentile(ordered, .5), p95_ms=percentile(ordered, .95),
                p99_ms=percentile(ordered, .99), p999_ms=percentile(ordered, .999),
                one_percent_low_fps=1000 / statistics.mean(worst), max_ms=ordered[-1])


def analyze_run(source, step, trim, approximate=False):
    run_id = step['runId']
    require(run_id and '/' not in run_id and '\\' not in run_id and run_id not in ('.', '..'), 'Invalid run ID')
    root = source.series.parent / run_id
    s = source.json(root / 'supervisor.json')
    anchor = source.json(root / 'presentmon-launch.json')
    scenario = source.json(root / 'request.json')
    pid = s['pid']
    require(s['status'] == 'completed' and s['effectiveProfilerMode'] == step['mode']
            and s['presentMonVerified'] is True and s['processExited'] is True
            and s['exitCode'] == 0 and not s['artifactsMayBePartial'] and not s['cleanupErrors']
            and s['presentMonExitCode'] == 0 and not s['presentMonKilled']
            and anchor['targetPid'] == pid, f'{run_id}: unverified capture')
    # Legacy supervisor versions could accept incomplete traces with exit code 0.
    for name in ('presentmon.stdout.txt', 'presentmon.stderr.txt'):
        diagnostic = source.console_text(root / name)
        loss = re.search(r'\b[1-9][0-9]*\s+(?:overflowed present events detected|ETW (?:events|buffers) were lost)\b',
                         diagnostic, re.IGNORECASE)
        require(loss is None, f'{run_id}: PresentMon data loss ({name}): {loss.group(0) if loss else ""}')
    require(source.text(root / 'runner/status.txt').strip() == 'completed', 'Runner not completed')
    events = [json.loads(line) for line in source.text(root / 'runner/events.jsonl').splitlines() if line.strip()]
    freq = int(anchor['qpcFrequency'])
    before, after = int(anchor['qpcBefore']), int(anchor['qpcAfter'])
    require(freq > 0 and 0 <= after - before <= freq * .01, 'Invalid or uncertain QPC anchor')
    midpoint = (before + after) / 2
    origin = utc(anchor['anchorUtc'])
    def to_qpc(event):
        return midpoint + (utc(event['utc']) - origin).total_seconds() * freq
    rows = source.rows(root / 'presentmon.csv')
    require(len(rows) == s['presentMonRows'] and len(rows) > 1, 'PresentMon row count mismatch')
    require({int(row['ProcessID']) for row in rows} == {pid}, 'Unexpected PID')
    chains = {row['SwapChainAddress'] for row in rows}
    require(len(chains) == 1 and next(iter(chains)), 'Multiple/unknown swap chains; no automatic selection')
    qpcs = [int(row['TimeInQPC']) for row in rows]
    intervals = [float(row['MsBetweenPresents']) for row in rows]
    require(all(math.isfinite(x) and x > 0 for x in intervals), 'Invalid Present interval')
    require(all(b > a and abs((b-a)*1000/freq - v) <= .05
                for a,b,v in zip(qpcs, qpcs[1:], intervals[1:])), 'QPC/Present discontinuity')
    songs = []
    # Use ordered verified events; require exactly one complete cycle per requested song.
    phases = ('song-start', 'gamecore-active', 'autoplay-verified', 'gameplay-returned-to-menu', 'results-verified', 'song-completed')
    if not approximate:
        phases = phases[:4] + ('gameplay-window',) + phases[4:]
    else:
        require(not any(e['stage'] == 'gameplay-window' for e in events), 'Native timing available; use native analysis')
    relevant = [e for e in events if e['stage'] in phases]
    specs = scenario['songs']
    require(len(relevant) == len(specs)*len(phases), 'Unexpected song event count')
    for i, spec in enumerate(specs):
        cycle = relevant[i*len(phases):(i+1)*len(phases)]
        require(tuple(e['stage'] for e in cycle) == phases, 'Unexpected song event order')
        times = [to_qpc(e) for e in cycle]
        elapsed = [float(e['elapsedMs']) for e in cycle]
        require(all(b >= a for a,b in zip(times,times[1:])) and all(b >= a for a,b in zip(elapsed,elapsed[1:])), 'Nonmonotonic journal')
        require(abs((times[-1]-times[0])/freq - (elapsed[-1]-elapsed[0])/1000) <= .1, 'Journal UTC/elapsed clock mismatch')
        by_stage = dict(zip(phases, cycle))
        identified = [by_stage[k] for k in ('song-start', 'gamecore-active', 'results-verified', 'song-completed')]
        if not approximate:
            identified.append(by_stage['gameplay-window'])
        for event in identified:
            require(f"hash={spec['hash']}".lower() in event['detail'].lower()
                    and f"characteristic={spec['characteristic']}" in event['detail']
                    and f"difficulty={spec['difficulty']}" in event['detail'], 'Song identity mismatch')
        require('siraScoreSubmissionEnabled=False' in by_stage['results-verified']['detail'], 'Submission guard not verified')
        if approximate:
            lo, hi = times[2], times[3]
        else:
            event = by_stage['gameplay-window']
            require(event['scene'] == 'MainMenu' and type(event['qpcFrequency']) is int and event['qpcFrequency'] == freq, 'Native QPC frequency/scene mismatch')
            require(event.get('qpcSource') == 'Windows QueryPerformanceCounter', 'Native QPC source unverified; Mono Stopwatch ticks cannot be aligned to PresentMon')
            lo, hi = event['qpcStart'], event['qpcEnd']
            require(type(lo) is int and type(hi) is int and 0 < lo < hi, 'Invalid native QPC window')
            # UTC is used only as a coarse sanity check, not to derive either bound.
            require(times[1] - freq*.5 <= lo < hi <= times[3] + freq*.5, 'Native window outside GameCore')
        lo, hi = lo + trim*freq, hi - trim*freq
        require(qpcs[0] <= lo < hi <= qpcs[-1], 'Analysis window not covered')
        # Include only intervals whose BOTH endpoints lie inside the window.
        values = [v for prev, q, v in zip(qpcs, qpcs[1:], intervals[1:]) if prev >= lo and q <= hi]
        coverage = sum(values)/1000 / ((hi-lo)/freq)
        require(.95 <= coverage <= 1.001, f'Low interval coverage: {coverage:.3f}')
        songs.append(dict(index=i, hash=spec['hash'], characteristic=spec['characteristic'], difficulty=spec['difficulty'],
                          window_seconds=(hi-lo)/freq, coverage=coverage, **metrics(values)))
    return dict(run_id=run_id, mode=step['mode'], repeat=step['repeat'], pid=pid,
                presentmon_rows=len(rows), swap_chain=next(iter(chains)), songs=songs)


def analyze(source, trim, approximate=False):
    manifest = source.json(source.series / 'series.json')
    plan = manifest['plan']
    require(manifest['schema'] == 1 and manifest['status'] == 'completed' and manifest['completed'] == len(plan) > 0, 'Series incomplete')
    accepted = [json.loads(line) for line in source.text(source.series / 'runs.jsonl').splitlines() if line.strip()]
    keys = ('runId', 'mode', 'repeat', 'position')
    require([tuple(x[k] for k in keys) for x in accepted] == [tuple(x[k] for k in keys) for x in plan], 'Accepted runs differ from plan')
    require(len({x['runId'] for x in plan}) == len(plan), 'Duplicate runs')
    runs = [analyze_run(source, step, trim, approximate) for step in plan]
    identities = lambda r: [(s['hash'],s['characteristic'],s['difficulty']) for s in r['songs']]
    require(all(identities(r) == identities(runs[0]) for r in runs), 'Song order mismatch')
    summary = []
    for mode in manifest['modes']:
        group = [r for r in runs if r['mode'] == mode]
        require(len(group) == manifest['repeats'], 'Unexpected repeat count')
        for index in range(len(runs[0]['songs'])):
            samples = [r['songs'][index] for r in group]
            summary.append(dict(mode=mode, song_index=index, runs=len(samples),
                median_of_run_metrics={key:statistics.median(s[key] for s in samples) for key in
                ('mean_fps','p50_ms','p95_ms','p99_ms','p999_ms','one_percent_low_fps','max_ms')}))
    return dict(schema=2, window=('autoplay-verified to gameplay-returned-to-menu; approximate' if approximate else
                                  'levelDidStartEvent to levelFinishedEvent; direct QPC, native gameplay lifecycle, not audio sample boundaries'),
                trim_seconds=trim, notes=['Present intervals, not display FPS', 'No outlier removal',
                'Series comparison inputs trusted from supervisor; not a complete environment equivalence check',
                ('QPC/UTC anchor assumes stable system clock' if approximate else 'Native bounds use direct QPC; UTC anchor used only for coarse sanity checks'), 'Run-level medians are descriptive, not significance tests'],
                runs=runs, summary=summary)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('series', type=Path, help='Series directory or ZIP containing series and sibling runs')
    parser.add_argument('--approximate', action='store_true', help='Analyze legacy archives without native timing markers')
    parser.add_argument('--trim-seconds', type=float, default=None, help='Margin per side (default 0 native, 2 legacy)')
    parser.add_argument('--output', type=Path, help='New JSON report path; default stdout')
    args = parser.parse_args()
    source = None
    try:
        trim = args.trim_seconds if args.trim_seconds is not None else (2 if args.approximate else 0)
        require(math.isfinite(trim) and trim >= 0, 'Invalid trim')
        source = Artifacts(args.series)
        report = json.dumps(analyze(source, trim, args.approximate), indent=2, allow_nan=False)
        if args.output:
            with args.output.open('x', encoding='utf-8') as output:
                output.write(report + '\n')
        else:
            print(report)
    except (OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as error:
        print(f'Analysis failed: {error}', file=sys.stderr)
        return 1
    finally:
        if source:
            source.close()
    return 0


if __name__ == '__main__':
    sys.exit(main())
