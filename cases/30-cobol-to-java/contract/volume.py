"""Writes a master file and a transaction file of realistic size for the parallel run, always the same ones.

    python3 volume.py <directory> [clean]

The full set has what thirty years leave in a master file: accounts opened before 2003 with a closing date of
99999999, internal accounts that begin with letters, names with umlauts, value dates before the last closing
and on a 31st that does not exist, a few transactions that must be rejected. "clean" leaves all of that out,
so that two versions can only differ in their arithmetic.
"""
import os, random, sys
from host import acct, txn, host_order

ACCOUNTS = 20000
SURNAMES = ["MUELLER", "SCHMIDT", "SCHNEIDER", "FISCHER", "WEBER", "MEYER", "WAGNER", "BECKER", "SCHULZ", "HOFFMANN",
            "KOCH", "RICHTER", "KLEIN", "WOLF", "NEUMANN", "SCHWARZ", "ZIMMERMANN", "BRAUN", "HARTMANN", "LANGE"]
UMLAUTS = ["MÜLLER", "SCHÄFER", "KÖNIG", "JÄGER", "GÜNTHER", "BÖHM", "GROSS-KRÜGER", "WEISS"]
FIRST = ["ERIKA", "MAX", "ANNA", "PETER", "URSULA", "KLAUS", "MONIKA", "JÜRGEN", "SABINE", "WOLFGANG", "PETRA", "DIETER"]


def generate(clean):
    rnd = random.Random(30)
    accounts, txns = [], []
    for i in range(ACCOUNTS):
        internal = not clean and i % 200 == 199
        no = ("CPD" if i % 400 == 199 else "ZWK") + f"{i:07d}" if internal else str(1000000000 + i * 37)
        product = "GIR" if internal else rnd.choices(["SPB", "TAG", "GIR", "FG2"], [55, 20, 22, 3])[0]
        opened_year = rnd.randint(1994, 2025)
        opened = f"{opened_year}{rnd.randint(1, 12):02d}{rnd.randint(1, 28):02d}"
        closed, status = "00000000", "A"
        if not clean and opened_year < 2003:
            closed = "99999999"
        if not clean and rnd.random() < 0.01:
            opened = f"2026{rnd.randint(7, 9):02d}{rnd.randint(1, 28):02d}"
            closed = "00000000"
        if rnd.random() < 0.04:
            status, closed = "C", f"{rnd.randint(2010, 2025)}{rnd.randint(1, 12):02d}{rnd.randint(1, 28):02d}"
        if product == "GIR":
            balance = rnd.randint(-800000, 1500000) / 100
        else:
            balance = int(rnd.lognormvariate(8.6, 1.3) * 100) / 100
        first = rnd.choice(FIRST)
        surname = rnd.choice(UMLAUTS) if rnd.random() < 0.08 else rnd.choice(SURNAMES)
        name = f"{surname}, {first}"
        if clean: name = name.replace("Ü", "UE").replace("Ä", "AE").replace("Ö", "OE")
        exempt = rnd.choice([0, 0, 0, 100, 400, 801, 1000]) if product != "GIR" else 0
        accounts.append(acct(no, f"{balance:.2f}", product=product, branch=f"{rnd.randint(1, 60):03d}", name=name,
                             status=status, opened=opened, closed=closed,
                             ytd=f"{rnd.randint(0, 40000) / 100:.2f}", exempt=f"{exempt:.2f}"))
        for _ in range(rnd.choices([0, 1, 3, 8], [40, 25, 25, 10])[0] if product != "SPB" else rnd.choice([0, 0, 1])):
            date = f"2026{rnd.randint(7, 9):02d}{rnd.randint(1, 30):02d}"
            if not clean:
                roll = rnd.random()
                if roll < 0.010: date = f"202606{rnd.randint(15, 29):02d}"       # value date before the last closing
                elif roll < 0.015: date = rnd.choice(["20260631", "20260931"])   # a 31st that does not exist
            amount = rnd.randint(-250000, 300000) / 100
            if not clean and rnd.random() < 0.002:
                txns.append(txn(no, date, "", raw_amount=rnd.choice(["", "000012,50", "?????????"])))
            else:
                txns.append(txn(no, date, f"{amount:.2f}", code="EZ" if amount > 0 else "AZ"))
        if not clean and rnd.random() < 0.003:
            txns.append(txn(str(1000000001 + i * 37), "20260815", "25.00"))      # no such account
    accounts.sort(key=lambda a: host_order(a[0]))
    txns.sort(key=lambda t: (host_order(t[0]), t[1]))
    return accounts, txns


if __name__ == "__main__":
    directory, clean = sys.argv[1], "clean" in sys.argv[2:]
    accounts, txns = generate(clean)
    os.makedirs(directory, exist_ok=True)
    with open(os.path.join(directory, "ACCTIN"), "wb") as f: f.write(b"".join(a[1] for a in accounts))
    with open(os.path.join(directory, "TXNIN"), "wb") as f: f.write(b"".join(t[2] for t in txns))
    print(f"{len(accounts)} accounts, {len(txns)} transactions ({'clean' if clean else 'full'} set)")
