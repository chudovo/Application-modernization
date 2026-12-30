"""The till system of a small chain: what it has sold, and what its export of a night contains."""
import zlib
from collections import defaultdict
from datetime import date, timedelta
from decimal import ROUND_HALF_UP, Decimal

ARTICLES = [("A100", "LEBENSMITTEL", Decimal("7.0")), ("A110", "LEBENSMITTEL", Decimal("7.0")),
            ("A200", "HAUSHALT", Decimal("19.0")), ("A210", "HAUSHALT", Decimal("19.0")),
            ("A300", "ZEITSCHRIFTEN", Decimal("7.0")), ("A400", "TEXTIL", Decimal("19.0"))]
REGIONS = [("01", "Nord", date(2019, 1, 1)), ("02", "Nord", date(2019, 1, 1)),
           ("03", "Sued", date(2019, 1, 1)), ("04", "West", date(2021, 6, 1))]
STORES = [store for store, _, _ in REGIONS]
CENT = Decimal("0.01")


def german(amount):
    return f"{amount:.2f}".replace(".", ",")


class Tills:
    """Everything the stores have sold. A store may deliver a day late, correct a line or cancel it."""

    def __init__(self):
        self.lines = {}
        self.articles = list(ARTICLES)
        self.regions = list(REGIONS)

    def sell(self, day, store, count=6, first=1, article=None):
        made = []
        for number in range(first, first + count):
            line_id = f"{day:%Y%m%d}-{store}-{number:04d}"
            seed = zlib.crc32(line_id.encode())
            line = {"line_id": line_id, "sold_on": str(day), "store": store,
                    "article": article or ARTICLES[seed % len(ARTICLES)][0],
                    "qty": str(1 + seed // 7 % 4), "gross": german(Decimal(199 + seed // 31 % 9800) / 100)}
            self.lines[line_id] = line
            made.append(line)
        return made

    def day(self, day, stores=STORES, count=6):
        for store in stores:
            self.sell(day, store, count)

    def export(self, day):
        """The export of the night after `day`: the lines of the last three days, as the tills know them now."""
        return [line for line in self.lines.values() if str(day - timedelta(days=2)) <= line["sold_on"] <= str(day)]

    def deliver(self, warehouse, day):
        warehouse.master_data(self.articles, self.regions)
        warehouse.deliver(self.export(day))

    # what the warehouse must show ---------------------------------------------------------------------------------
    def expected(self, line, region=None):
        groups = {article: (group, rate) for article, group, rate in self.articles}
        group, rate = groups.get(line["article"], ("SONSTIGE", Decimal("19.0")))
        gross = Decimal(line["gross"].replace(",", ".")).quantize(CENT, ROUND_HALF_UP)
        net = (gross / (1 + rate / 100)).quantize(CENT, ROUND_HALF_UP)
        return {"line_id": line["line_id"], "sold_on": line["sold_on"], "store": line["store"],
                "region": region or {store: name for store, name, _ in self.regions}[line["store"]],
                "article": line["article"], "article_group": group, "qty": int(line["qty"]), "gross": gross,
                "vat_rate": rate, "net": net, "vat": gross - net}

    def expected_fact(self, days=None, skip=()):
        return [self.expected(line) for line_id, line in sorted(self.lines.items())
                if line_id not in skip and (days is None or line["sold_on"] in {str(day) for day in days})]

    @staticmethod
    def daily(fact_rows):
        total = defaultdict(lambda: dict(lines=0, qty=0, gross=Decimal(0), net=Decimal(0)))
        for row in fact_rows:
            cell = total[(row["sold_on"], row["region"])]
            cell["lines"] += 1
            cell["qty"] += row["qty"]
            cell["gross"] += row["gross"]
            cell["net"] += row["net"]
        return dict(total)
