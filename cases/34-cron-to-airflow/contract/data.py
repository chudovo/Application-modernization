"""The till exports the scenarios deliver, and what a correct report of them looks like. The expected texts are
written out here a second time on purpose: the checks do not ask the scripts what the right answer is."""
from datetime import date, timedelta

STORES = [("01", "Mitte"), ("02", "Bahnhof"), ("03", "Südstadt")]
OPERATIONS, MANAGEMENT = "betrieb@example.com", "filialleitung@example.com"


def euros(cents):
    return f"{cents // 100:,}".replace(",", ".") + f",{cents % 100:02d}"


def receipts(store, day):
    """(receipt, time, cents) of a store on a day: between four and six receipts, the same on every call."""
    seed = day.toordinal() % 97 + int(store) * 7
    return [(f"{int(store)}{i:03d}", f"{7 + i:02d}:{seed * i % 60:02d}", 250 + (seed + i * 37) * 13 % 4000)
            for i in range(1, 4 + int(store))]


def export_name(store, day):
    return f"sales-{store}-{day:%Y%m%d}.csv"


def export_text(store, day, cut_after=None):
    """The file a till writes. cut_after=2: the upload broke off in the third receipt."""
    lines = [f"{receipt};{time};{euros(cents)}" for receipt, time, cents in receipts(store, day)]
    if cut_after is not None:
        lines = lines[:cut_after] + [lines[cut_after][:-7]]
    return "receipt;time;amount\n" + "\n".join(lines) + "\n"


def deliver(etl, day, stores=("01", "02", "03"), cut=()):
    for store in stores:
        etl.write("incoming/" + export_name(store, day), export_text(store, day, 2 if store in cut else None))


def totals(day, stores=("01", "02", "03"), corrected=None):
    """{store: (receipts, cents)}; corrected: {(store, receipt): cents}"""
    answer = {}
    for store in stores:
        rows = [(receipt, (corrected or {}).get((store, receipt), cents)) for receipt, _, cents in receipts(store, day)]
        answer[store] = (len(rows), sum(cents for _, cents in rows))
    return answer


def report_csv(totals):
    lines = ["store;name;receipts;revenue"]
    for store, name in STORES:
        lines.append(f"{store};{name};{totals[store][0]};{euros(totals[store][1])}" if store in totals
                     else f"{store};{name};;")
    return "\n".join(lines) + "\n"


def report_text(day, totals):
    lines = [f"Tagesumsatz {day:%d.%m.%Y}", ""]
    for store, name in STORES:
        lines.append(f"{store} {name:<12}{totals[store][0]:>4} Belege {euros(totals[store][1]):>12} EUR"
                     if store in totals else f"{store} {name:<12}     keine Daten")
    lines.append(f"   {'Summe':<12}{sum(t[0] for t in totals.values()):>4} Belege "
                 f"{euros(sum(t[1] for t in totals.values())):>12} EUR")
    return "\n".join(lines)


def day_before(night):
    return night - timedelta(days=1)


def keys(store, day):
    return sorted(receipt for receipt, _, _ in receipts(store, day))
