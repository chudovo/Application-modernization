#!/usr/bin/env python3
"""Runs a JCL job on a directory of files. Written for this case; it is not z/OS and not an emulator of it.

It implements the part of JCL that INTQ.jcl uses, the way the IBM manuals describe it, and stops with an error
on anything else. What it does, and so what the "before" column of this case rests on:

  statements   JOB, SET, EXEC PGM=, DD, comments, continuation, in-stream data, the null statement
  symbols      &NAME in JCL statements; in in-stream data only with SYMBOLS=JCLONLY
  COND         on EXEC: a step is BYPASSED if one of its tests is true. A test against a step that did not
               run is ignored. After an abend only steps with EVEN or ONLY run. ONLY runs only after an abend.
  DISP         (status, normal, abnormal). The abnormal disposition is taken after an abend only: a step that
               ends with return code 12 has ended normally. NEW for a name that is cataloged, OLD or SHR for
               one that is not: JCL error, the step does not run and the job ends.
  GDG          relative generations. (0) and (+1) are resolved at the first reference in the job and mean the
               same data sets until the job ends. A new generation rolls in at the end of its step; with the
               limit exceeded the oldest one is scratched.
  RESTART      the job starts at the named step, as with RESTART= on the JOB statement.
  programs     IEFBR14, IEBGENER (a copy, SYSIN DUMMY), SORT (SORT FIELDS with CH keys, OPTION EQUALS).
               Any other program is a command given with --pgm NAME=command. It gets its data sets as
               DD_<ddname> in the environment and in-stream SYSIN on standard input. Its exit code is the
               return code. Ending by a signal is an abend.

Not modeled: JES, classes and priorities, allocation of space, volumes, enqueues between jobs (DISP=OLD does
not lock anything here), PROCs, INCLUDE, IF/THEN/ELSE, checkpoints, system abend codes, SMS, RACF.

A data set is a file with its name in the catalog directory. A GDG base is a file NAME.gdg holding the limit.
"""
import argparse, json, os, re, shlex, subprocess, sys

DD_KEYWORDS = {"DSN", "DISP", "SYSOUT", "UNIT", "SPACE", "DCB", "SYMBOLS", "VOL", "RECFM", "LRECL", "BLKSIZE"}
EXEC_KEYWORDS = {"PGM", "COND", "PARM", "REGION", "TIME"}
HOST = "cp273"  # the files of this case are in ISO-8859-1; CH keys are compared the way the host would


class JclError(Exception):
    pass


def split_top(text, sep=","):
    """Splits at separators that are not inside parentheses or quotes."""
    parts, depth, quoted, current = [], 0, False, ""
    for ch in text:
        if ch == "'": quoted = not quoted
        if not quoted:
            if ch == "(": depth += 1
            if ch == ")": depth -= 1
            if ch == sep and depth == 0:
                parts.append(current); current = ""; continue
        current += ch
    parts.append(current)
    return parts


def parameter_field(rest):
    """The parameter field ends at the first blank outside quotes; what follows is a comment."""
    quoted, out = False, ""
    for ch in rest:
        if ch == "'": quoted = not quoted
        if ch == " " and not quoted: break
        out += ch
    return out


def unparen(value):
    return value[1:-1] if value.startswith("(") and value.endswith(")") else value


class Statement:
    def __init__(self, name, op, params, line):
        self.name, self.op, self.line = name, op, line
        self.positional, self.keywords, self.data, self.symbols = [], {}, None, False
        for p in split_top(params) if params else []:
            m = re.match(r"^([A-Z][A-Z0-9.]*)=(.*)$", p)
            if m: self.keywords[m.group(1)] = m.group(2)
            else: self.positional.append(p)


def parse(text, overrides):
    """Returns the statements of the job with symbols substituted."""
    symbols, statements, lines, i = dict(), [], text.splitlines(), 0

    def substitute(s, where):
        def repl(m):
            if m.group(1) not in symbols: raise JclError(f"line {where}: symbol &{m.group(1)} is not set")
            return symbols[m.group(1)]
        return re.sub(r"&([A-Z][A-Z0-9]*)\.?", repl, s)

    while i < len(lines):
        raw = lines[i][:71].rstrip(); i += 1; number = i
        if raw.startswith("//*") or raw == "": continue
        if raw == "//": break
        if not raw.startswith("//"): raise JclError(f"line {number}: not a JCL statement: {raw}")
        m = re.match(r"^//(\S*)\s+(\S+)\s*(.*)$", raw)
        if not m: raise JclError(f"line {number}: cannot read {raw}")
        name, op, field = m.group(1), m.group(2), parameter_field(m.group(3))
        while field.endswith(","):
            while lines[i].startswith("//*"): i += 1
            cont = lines[i][:71]; i += 1
            if not re.match(r"^//\s{1,13}\S", cont): raise JclError(f"line {i}: continuation expected")
            field += parameter_field(cont[2:].lstrip())
        field = substitute(field, number)
        if op == "SET":
            for p in split_top(field):
                key, _, value = p.partition("=")
                symbols[key] = overrides.get(key, value)
            continue
        st = Statement(name, op, field, number)
        if op == "DD" and st.positional[:1] == ["*"]:
            st.symbols = st.keywords.get("SYMBOLS") == "JCLONLY"
            st.data = []
            while i < len(lines) and not lines[i].startswith("/*") and not lines[i].startswith("//"):
                st.data.append(substitute(lines[i], i + 1) if st.symbols else lines[i]); i += 1
            if i < len(lines) and lines[i].startswith("/*"): i += 1
        statements.append(st)
    return statements


class Dd:
    def __init__(self, name):
        self.name, self.parts = name, []       # a concatenation has several parts


class Step:
    def __init__(self, st):
        self.name, self.pgm, self.dds = st.name, st.keywords.get("PGM"), []
        unknown = set(st.keywords) - EXEC_KEYWORDS
        if unknown or not self.pgm: raise JclError(f"line {st.line}: EXEC {', '.join(sorted(unknown)) or 'without PGM'} is not supported")
        self.tests, self.even, self.only = [], False, False
        cond = st.keywords.get("COND")
        if cond:
            items = split_top(unparen(cond))
            if items and re.match(r"^\d+$", items[0]): items = [cond]      # COND=(4,LT) is one test
            for item in items:
                if item == "EVEN": self.even = True
                elif item == "ONLY": self.only = True
                else:
                    t = split_top(unparen(item))
                    if len(t) not in (2, 3) or t[1] not in ("GT", "GE", "EQ", "NE", "LT", "LE"):
                        raise JclError(f"line {st.line}: COND test {item}")
                    self.tests.append((int(t[0]), t[1], t[2] if len(t) == 3 else None))


OPERATORS = {"GT": lambda a, b: a > b, "GE": lambda a, b: a >= b, "EQ": lambda a, b: a == b,
             "NE": lambda a, b: a != b, "LT": lambda a, b: a < b, "LE": lambda a, b: a <= b}


class Catalog:
    def __init__(self, directory):
        self.dir, self.bases = directory, {}      # bases: what (0) meant at the first reference in this job

    def path(self, dsn): return os.path.join(self.dir, dsn)
    def exists(self, dsn): return os.path.exists(self.path(dsn))

    def generations(self, base):
        prefix = base + ".G"
        return sorted(f for f in os.listdir(self.dir) if re.fullmatch(re.escape(prefix) + r"\d{4}V00", f))

    def resolve(self, dsn, line):
        """BANK.X(+1) to BANK.X.G0008V00. The base generation is fixed at the first reference in the job."""
        for q in re.sub(r"\(.*\)$", "", dsn).split("."):
            if not re.fullmatch(r"[A-Z#$@][A-Z0-9#$@]{0,7}", q): raise JclError(f"line {line}: qualifier {q} in {dsn}")
        if len(dsn) > 44: raise JclError(f"line {line}: {dsn} is longer than 44 characters")
        m = re.fullmatch(r"(.+)\(([+-]?\d+)\)", dsn)
        if not m: return dsn, None
        base, relative = m.group(1), int(m.group(2))
        if not os.path.exists(self.path(base + ".gdg")): raise JclError(f"line {line}: {base} is not a generation data group")
        if base not in self.bases:
            self.bases[base] = [int(g[-7:-3]) for g in self.generations(base)]
        known = self.bases[base]
        if relative > 0:
            number = (known[-1] if known else 0) + relative
        else:
            if len(known) < 1 - relative: raise JclError(f"line {line}: IEF212I {dsn} - DATA SET NOT FOUND")
            number = known[relative - 1]
        return f"{base}.G{number:04d}V00", base

    def roll_in(self, base, log):
        limit = json.load(open(self.path(base + ".gdg")))["limit"]
        for old in self.generations(base)[:-limit]:
            os.remove(self.path(old)); log(f"          {old} ROLLED OFF AND SCRATCHED")


def host_key(record, fields):
    return b"".join(record[p - 1:p - 1 + n].decode("latin-1").encode(HOST, "replace") for p, n in fields)


def run_sort(inputs, output, control, log):
    fields, equals = None, False
    for card in control:
        card = card.strip()
        m = re.fullmatch(r"SORT FIELDS=\((.*)\)", card)
        if m:
            f = m.group(1).split(",")
            if len(f) % 4 or any(f[i + 2] != "CH" or f[i + 3] != "A" for i in range(0, len(f), 4)):
                log(f"          SORT: ONLY CH,A KEYS ARE SUPPORTED: {card}"); return 16
            fields = [(int(f[i]), int(f[i + 1])) for i in range(0, len(f), 4)]
        elif card == "OPTION EQUALS": equals = True
        elif card: log(f"          SORT: CONTROL STATEMENT NOT SUPPORTED: {card}"); return 16
    if not fields: log("          SORT: NO SORT STATEMENT"); return 16
    data = b"".join(open(p, "rb").read() for p in inputs)
    if len(data) % 40: log("          SORT: INPUT IS NOT A MULTIPLE OF LRECL 40"); return 16
    records = [data[i:i + 40] for i in range(0, len(data), 40)]
    if not equals:
        # Without EQUALS the order of records with equal keys is not defined. To keep that from going
        # unnoticed, this sort turns them round.
        records.reverse()
    records.sort(key=lambda r: host_key(r, fields))
    with open(output, "wb") as f: f.write(b"".join(records))
    log(f"          SORT: {len(records)} RECORDS")
    return 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("jcl"); ap.add_argument("--catalog", required=True); ap.add_argument("--sysout", required=True)
    ap.add_argument("--set", action="append", default=[]); ap.add_argument("--restart")
    ap.add_argument("--pgm", action="append", default=[]); ap.add_argument("--summary")
    args = ap.parse_args()
    overrides = dict(s.split("=", 1) for s in args.set)
    programs = dict(p.split("=", 1) for p in args.pgm)
    os.makedirs(args.sysout, exist_ok=True)
    lines, summary = [], {"steps": [], "ended": "NORMAL", "maxcc": 0}

    def log(message): lines.append(message); print(message)

    def finish(code):
        if args.summary: json.dump(summary, open(args.summary, "w"), indent=1)
        sys.exit(code)

    try:
        statements = parse(open(args.jcl).read(), overrides)
        job, steps = None, []
        for st in statements:
            if st.op == "JOB": job = st.name
            elif st.op == "EXEC": steps.append(Step(st))
            elif st.op == "DD":
                if not steps: raise JclError(f"line {st.line}: DD before the first EXEC")
                unknown = set(st.keywords) - DD_KEYWORDS
                if unknown: raise JclError(f"line {st.line}: DD parameter {', '.join(sorted(unknown))} is not supported")
                if st.name: steps[-1].dds.append(Dd(st.name))
                elif not steps[-1].dds: raise JclError(f"line {st.line}: concatenation without a DD name")
                steps[-1].dds[-1].parts.append(st)
            else: raise JclError(f"line {st.line}: {st.op} is not supported")
        if args.restart and args.restart not in [s.name for s in steps]: raise JclError(f"RESTART={args.restart}: no such step")
    except JclError as e:
        log(f"IEFC  JCL ERROR  {e}"); summary["ended"] = "JCL ERROR"; finish(98)

    catalog, results, abended = Catalog(args.catalog), {}, False
    log(f"JOB {job}" + (f"  RESTART={args.restart}" if args.restart else ""))
    started = not args.restart

    for step in steps:
        if not started:
            if step.name != args.restart: continue
            started = True

        # ---- COND ----
        bypass = any(OPERATORS[op](code, results[s]) for code, op, name in step.tests
                     for s in ([name] if name else list(results)) if s in results)
        if abended: run = (step.even or step.only) and not bypass
        else: run = not step.only and not bypass
        if not run:
            log(f"{step.name:8}  {step.pgm:8}  NOT RUN ({'ABEND IN AN EARLIER STEP' if abended and not (step.even or step.only) else 'COND'})")
            summary["steps"].append({"step": step.name, "status": "FLUSH"}); continue

        # ---- allocation: all data sets of the step, or none ----
        allocated, env, stdin, error = [], dict(os.environ), b"", None
        try:
            for dd in step.dds:
                paths = []
                for part in dd.parts:
                    if part.data is not None:
                        cards = "".join(line.ljust(80)[:80] for line in part.data)
                        paths.append(("instream", cards, part.data)); continue
                    if part.positional[:1] == ["DUMMY"]: paths.append(("dummy", None, None)); continue
                    if "SYSOUT" in part.keywords:
                        paths.append(("sysout", os.path.join(args.sysout, f"{job}.{step.name}.{dd.name}"), None)); continue
                    if "DSN" not in part.keywords: raise JclError(f"line {part.line}: DD without DSN, SYSOUT, * or DUMMY")
                    disp = split_top(unparen(part.keywords.get("DISP", "NEW")))
                    status = disp[0] or "NEW"
                    normal = disp[1] if len(disp) > 1 and disp[1] else ("DELETE" if status == "NEW" else "KEEP")
                    abnormal = disp[2] if len(disp) > 2 and disp[2] else normal
                    dsn, base = catalog.resolve(part.keywords["DSN"], part.line)
                    there = catalog.exists(dsn)
                    if status == "MOD": status = "OLD+" if there else "NEW"
                    if status == "NEW" and there: raise JclError(f"{dd.name}: {dsn} - DUPLICATE NAME IN CATALOG")
                    if status in ("OLD", "SHR") and not there: raise JclError(f"{dd.name}: IEF212I {dsn} - DATA SET NOT FOUND")
                    allocated.append((dsn, base, status, normal, abnormal))
                    paths.append(("dataset", catalog.path(dsn), status))
                dd.resolved = paths
        except JclError as e:
            log(f"{step.name:8}  {step.pgm:8}  JCL ERROR  {e}")
            log(f"JOB {job} ENDED - JCL ERROR")
            summary["steps"].append({"step": step.name, "status": "JCL ERROR"})
            summary["ended"], summary["failed"] = "JCL ERROR", step.name
            finish(98)

        def one(name):
            found = [d for d in step.dds if d.name == name]
            return found[0].resolved if found else None

        # ---- the program ----
        rc, signal = 0, None
        if step.pgm == "IEFBR14":
            pass
        elif step.pgm == "IEBGENER":
            source, target = one("SYSUT1"), one("SYSUT2")
            if not source or not target or one("SYSIN") is None or one("SYSPRINT") is None: rc = 12
            else:
                data = b"".join(open(p, "rb").read() if kind == "dataset" else p.encode("latin-1") for kind, p, _ in source)
                with open(target[0][1], "ab" if target[0][2] == "OLD+" else "wb") as f: f.write(data)
        elif step.pgm == "SORT":
            control = one("SYSIN")
            rc = run_sort([p for _, p, _ in one("SORTIN")], one("SORTOUT")[0][1], control[0][2] if control else [], log)
        elif step.pgm in programs:
            for dd in step.dds:
                kind, path, extra = dd.resolved[0]
                if kind in ("dataset", "sysout"): env["DD_" + dd.name] = path
                elif kind == "instream" and dd.name == "SYSIN": stdin = ("\n".join(extra) + "\n").encode("latin-1")
            out = env.pop("DD_SYSOUT", os.devnull)
            with open(out, "wb") as console:
                done = subprocess.run(shlex.split(programs[step.pgm]), input=stdin, env=env, stdout=console, stderr=subprocess.STDOUT)
            if done.returncode < 0: signal = -done.returncode
            else: rc = done.returncode
        else:
            log(f"{step.name:8}  {step.pgm:8}  ABEND S806  PROGRAM NOT FOUND"); signal = 806

        # ---- disposition ----
        for dsn, base, status, normal, abnormal in allocated:
            disposition = abnormal if signal else normal
            path = catalog.path(dsn)
            if disposition == "DELETE":
                if os.path.exists(path): os.remove(path)
            else:
                if not os.path.exists(path): open(path, "wb").close()     # allocated and never opened: empty
                if status == "NEW" and base: catalog.roll_in(base, log)
            if status in ("NEW", "OLD") or disposition == "DELETE":
                log(f"          {dsn:36} {'DELETED' if disposition == 'DELETE' else 'CATALOGED' if status == 'NEW' else 'KEPT'}")

        if signal:
            abended = True
            log(f"{step.name:8}  {step.pgm:8}  ABEND")
            summary["steps"].append({"step": step.name, "status": "ABEND"})
            summary.setdefault("failed", step.name)
        else:
            results[step.name] = rc
            log(f"{step.name:8}  {step.pgm:8}  RC={rc:04d}")
            summary["steps"].append({"step": step.name, "status": "RC", "rc": rc})
            summary["maxcc"] = max(summary["maxcc"], rc)
            if rc > 4: summary.setdefault("failed", step.name)

    if abended:
        summary["ended"] = "ABEND"; log(f"JOB {job} ENDED - ABEND"); finish(99)
    log(f"JOB {job} ENDED - MAXCC={summary['maxcc']:04d}")
    finish(summary["maxcc"])


if __name__ == "__main__":
    main()
