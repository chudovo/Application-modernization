"""The test's own view of the files: builds the input the way the host stores it, runs one version of the
interest run and reads back what it wrote. Nothing here is shared with the COBOL or the Java code.

Two encodings:
  ascii   the files as GnuCOBOL on Linux reads them: text in ISO-8859-1, signed zoned numbers with the host's
          overpunch characters ({ A-I positive, } J-R negative), packed numbers byte for byte as on the host
  ebcdic  the files as they lie on the host: text in code page 273 (Germany), zoned numbers with the sign in
          the upper half of the last byte. Only the Java version can read these.
"""
import os, shlex, subprocess, tempfile
from dataclasses import dataclass, field
from decimal import Decimal

ENCODING = os.environ.get("INTRUN_ENCODING", "ascii")
TEXT = "cp273" if ENCODING == "ebcdic" else "latin-1"
CARD = "2026063020260930"


def text(value, length):
    raw = value.encode(TEXT)
    assert len(raw) <= length, value
    return raw + " ".encode(TEXT) * (length - len(raw))


def digits_of(value, digits, scale):
    n = int((Decimal(value) * 10 ** scale).to_integral_exact())
    s = str(abs(n)).rjust(digits, "0")
    assert len(s) == digits, value
    return n < 0, s


def packed(value, digits, scale, signed=True):
    negative, s = digits_of(value, digits, scale)
    if len(s) % 2 == 0: s = "0" + s
    return bytes.fromhex(s + ("d" if negative else "c" if signed else "f"))


def unpacked(raw, scale):
    h = raw.hex()
    n = int(h[:-1])
    return Decimal(-n if h[-1] == "d" else n).scaleb(-scale)


def zoned(value, digits, scale):
    """A signed zoned number, PIC S9(n)V9(m), sign on the last digit."""
    negative, s = digits_of(value, digits, scale)
    if ENCODING == "ebcdic":
        return bytes(0xF0 + int(c) for c in s[:-1]) + bytes([(0xD0 if negative else 0xC0) + int(s[-1])])
    return (s[:-1] + ("}JKLMNOPQR" if negative else "{ABCDEFGHI")[int(s[-1])]).encode("latin-1")


def unzoned(raw, scale):
    if ENCODING == "ebcdic":
        n = int("".join(str(b & 0x0F) for b in raw))
        return Decimal(-n if raw[-1] >> 4 == 0xD else n).scaleb(-scale)
    s = raw.decode("latin-1")
    last = s[-1]
    if last in "}JKLMNOPQR": n = -int(s[:-1] + str("}JKLMNOPQR".index(last)))
    elif last in "{ABCDEFGHI": n = int(s[:-1] + str("{ABCDEFGHI".index(last)))
    else: n = int(s)
    return Decimal(n).scaleb(-scale)


def number(value, length):
    """An unsigned zoned number, PIC 9(n): a date, a sequence number."""
    return str(value).rjust(length, "0").encode(TEXT)


def host_order(key):
    """The order of the host: letters before digits."""
    return key.encode("cp273")


def acct(no, balance="0.00", product="SPB", branch="001", name="MUSTERMANN, ERIKA", status="A",
         opened="19990104", closed="00000000", ytd="0.00", exempt="0.00"):
    raw = (text(no, 10) + text(branch, 3) + text(name, 30) + text(product, 3) + text(status, 1)
           + packed(balance, 11, 2) + number(opened, 8) + number(closed, 8)
           + packed(ytd, 9, 2) + packed(exempt, 7, 2, signed=False) + text("", 2))
    assert len(raw) == 80
    return no, raw


def txn(no, date, amount, code="EZ", info="", raw_amount=None):
    amount_field = text(raw_amount, 9) if raw_amount is not None else zoned(amount, 9, 2)
    raw = text(no, 10) + text(date, 8) + amount_field + text(code, 2) + text(info, 11)
    assert len(raw) == 40
    return no, date, raw


@dataclass
class Account:
    raw: bytes
    no: str = ""; branch: str = ""; name: str = ""; product: str = ""; status: str = ""
    balance: Decimal = None; opened: str = ""; closed: str = ""; ytd: Decimal = None; exempt: Decimal = None

    def __post_init__(self):
        r, t = self.raw, lambda a, b: self.raw[a:b].decode(TEXT)
        self.no, self.branch, self.name = t(0, 10), t(10, 13), t(13, 43).rstrip()
        self.product, self.status = t(43, 46), t(46, 47)
        self.balance, self.opened, self.closed = unpacked(r[47:53], 2), t(53, 61), t(61, 69)
        self.ytd, self.exempt = unpacked(r[69:74], 2), unpacked(r[74:78], 2)


@dataclass
class Posting:
    raw: bytes
    branch: str = ""; seq: str = ""; no: str = ""; code: str = ""; amount: Decimal = None; date: str = ""

    def __post_init__(self):
        t = lambda a, b: self.raw[a:b].decode(TEXT)
        self.branch, self.seq, self.no, self.code = t(0, 3), t(3, 7), t(7, 17), t(17, 19)
        self.amount, self.date = unzoned(self.raw[19:28], 2), t(28, 36)


@dataclass
class Reject:
    raw: bytes
    no: str = ""; date: str = ""; reason: str = ""

    def __post_init__(self):
        t = lambda a, b: self.raw[a:b].decode(TEXT)
        self.no, self.date, self.reason = t(0, 10), t(10, 18), t(40, 42)


@dataclass
class Result:
    rc: int
    console: str
    master: bytes
    ledger: bytes
    rejected: bytes
    protocol: list = field(default_factory=list)

    @property
    def accounts(self): return [Account(self.master[i:i + 80]) for i in range(0, len(self.master) - 79, 80)]
    @property
    def postings(self): return [Posting(self.ledger[i:i + 40]) for i in range(0, len(self.ledger) - 39, 40)]
    @property
    def rejects(self): return [Reject(self.rejected[i:i + 42]) for i in range(0, len(self.rejected) - 41, 42)]

    def account(self, no):
        found = [a for a in self.accounts if a.no == no]
        assert len(found) == 1, f"account {no} is in the new master {len(found)} times"
        return found[0]

    def postings_of(self, no): return [(p.code, p.amount) for p in self.postings if p.no == no]


def run_files(directory, card=CARD):
    """Runs the version under test on the files in a directory. Returns exit code and console output."""
    env = dict(os.environ, INTRUN_ENCODING=ENCODING)
    for dd in ("ACCTIN", "TXNIN", "ACCTOUT", "GLOUT", "REJOUT", "PRTOUT"):
        env["DD_" + dd] = os.path.join(directory, dd)
    done = subprocess.run(shlex.split(os.environ["INTRUN"]), input=(card + "\n").encode("latin-1"), env=env,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300)
    return done.returncode, done.stdout.decode("latin-1")


def run(accounts, txns=(), card=CARD, as_given=False):
    """Writes the two input files, sorted as step SORT01 leaves them unless as_given, and runs the version."""
    if not as_given:
        accounts = sorted(accounts, key=lambda a: host_order(a[0]))
        txns = sorted(txns, key=lambda t: (host_order(t[0]), t[1]))
    with tempfile.TemporaryDirectory() as d:
        with open(os.path.join(d, "ACCTIN"), "wb") as f: f.write(b"".join(a[1] for a in accounts))
        with open(os.path.join(d, "TXNIN"), "wb") as f: f.write(b"".join(t[2] for t in txns))
        rc, console = run_files(d, card)
        def read(name):
            path = os.path.join(d, name)
            return open(path, "rb").read() if os.path.exists(path) else b""
        protocol = read("PRTOUT").decode(TEXT).replace("\x85", "\n").splitlines()
        return Result(rc, console, read("ACCTOUT"), read("GLOUT"), read("REJOUT"), protocol)
