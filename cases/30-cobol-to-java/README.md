# Case 30: COBOL to Java

The quarterly interest run of a savings bank as a COBOL batch program (`INTRUN`, 362 lines, three copybooks), and
the same run as a Java 21 program that reads the same files and writes the same files, byte for byte.

A contract of 26 checks builds a master file and a transaction file, runs one version and reads what it wrote. It
does not know which version runs. The COBOL program passes all of it. A Java translation written paragraph by
paragraph, with the types a Java developer would choose, passes 15. On 20,000 generated accounts it stops at the
tenth record with a stack trace; on a set cleaned of everything it cannot read, 11,618 of 20,000 balances differ
from the old run, by 0.22 EUR at most.

The COBOL program is compiled with GnuCOBOL on Linux. No mainframe was involved. What that does and does not
prove is listed under [What is verified, and what is not](#what-is-verified-and-what-is-not).

| | Before | After |
|---|---|---|
| Language | COBOL, fixed format, `DECIMAL-POINT IS COMMA` | Java 21, no libraries |
| Compiler and runtime | GnuCOBOL 3.1.2 with `-std=ibm -fsign=EBCDIC` | Temurin 21.0.13 |
| Numbers | `PIC` clauses: every store cuts to the size of the field | `BigDecimal`, stored through a `Pic` that cuts the same way |
| Dates | numbers of eight digits | numbers of eight digits |
| Keys | compared in the collating sequence of the host | compared in the collating sequence of the host |
| Files | master 80 bytes with COMP-3, transactions and postings 40 bytes with zoned numbers | the same files; text converted or in EBCDIC (code page 273) |
| Return code | 0, 4, 12, 16 | 0, 4, 12, 16 as exit code |
| Contract | 26 / 26 | 26 / 26, and 26 / 26 on EBCDIC files |
| Parallel run, 20,000 accounts | | all four files identical to the COBOL run |

## Layout

```
before/INTRUN.cbl   the interest run; before/copy/ the record layouts of master, transactions and postings
first-port/         the program translated paragraph by paragraph into Java
after/              the Java program that passes the contract
contract/           test_contract.py (26 checks), host.py (the test's own reader and writer of the files),
                    volume.py (20,000 accounts for the parallel run), compare.py (old run against new run)
scripts/            expect-failed.py: the build is green only if the first port fails exactly as described
run.sh              builds one version and runs the contract or the parallel run
```

## The run

`INTRUN` reads a card with the last and the current closing date, the account master sorted by account number and
the transactions of the quarter sorted by account number and value date. For every account it adds up interest
numbers (balance times days by 100, a month has 30 days), turns them into credit and debit interest with the rate
of the product, takes withholding tax and solidarity surcharge from the credit interest above the customer's
exemption order, and writes the new master record and the postings for the general ledger. Transactions it cannot
apply go to a reject file with a reason. A protocol carries the control totals. The step ends with return code 0,
4 if anything was rejected, 12 if the master is out of sequence, 16 if the card is invalid.

## What the first port got wrong

`first-port/` follows the COBOL program paragraph by paragraph. It decodes COMP-3 and zoned numbers correctly. Where
the COBOL has a `PIC S9(9)V99` it has a `BigDecimal`, where the COBOL has a date it has a `LocalDate`, where the
COBOL compares two keys it calls `compareTo`. Fifteen checks about ordinary days pass. The eleven that fail:

| Check | What the old program does | What the first port does |
|---|---|---|
| 16 | `COMPUTE WS-INT-CR = ...` without `ROUNDED`: 3.125 is stored as 3.12 | rounds to 3.13 |
| 17 | an interest number is a `PIC S9(11)`: 2,882.97 is stored as 2,882, for every stretch of days | keeps the fraction; the interest is 10.01 instead of 10.00 |
| 18 | tax 2.5075 is stored as 2.50, the surcharge 0.1375 on it as 0.13 | 2.51 and 0.14 |
| 19 | the name is 30 bytes and is never looked at | decodes the name and writes it with `getBytes()`: `MÜLLER` takes 7 bytes in UTF-8, the record is 81 bytes long and every record behind it is shifted |
| 20 | a closing date of 99999999, the convention until 2003, is a number greater than the end of the period | `LocalDate.parse` throws; exit code 1, the output files end in the middle |
| 21 | a value date of 31 June is in the data; day 31 counts as day 30 | the same exception |
| 22 | on the host a letter sorts before a digit, and the files are sorted that way | `compareTo` puts digits first: the master with internal accounts (`CPD...`) is reported out of sequence, return code 12 |
| 23 | a master sorted the way a PC sorts is out of sequence: return code 12 | accepts it |
| 24 | the posting number is a `PIC 9(4)`: after 9999 comes 0000 | writes 10000; the record is 41 bytes long |
| 25 | the number of days is a `PIC 9(3)` without a sign: a value date ten days before the last closing counts as ten days | counts minus ten days; 39.17 instead of 44.16 |
| 26 | the protocol prints a negative total as `35,25-` | prints `-35,25` |

Three of these are money on ordinary accounts (16, 17, 18) and need no unusual data at all. Two stop the run on
data that has been in the master for twenty years (20, 21). Three damage a file for whoever reads it next (19, 24,
and 26 if the protocol is read by a program). Two are about the order of the files (22, 23). One is a behavior
of the old program that nobody would specify today (25).

None of this is visible in the COBOL procedure division. It is in the data division: in the `PIC` of the field
that receives a result.

## The parallel run

`contract/volume.py` writes a master of 20,000 accounts and 19,751 transactions, always the same ones: 5,454
accounts were opened before 2003 and carry 99999999 as closing date, 100 are internal accounts that begin with
letters, 2,951 names have an umlaut, some value dates lie before the last closing or on a 31st that does not
exist, 759 transactions must be rejected. `run.sh ... parallel` runs the COBOL program and a
Java version on these files and compares everything they wrote.

| | Exit code | Master | Postings | Rejects | Protocol |
|---|---|---|---|---|---|
| COBOL | 4 | 1,600,000 bytes | 29,771 records | 759 records | 352 bytes |
| Java, finished | 4 | identical | identical | identical | identical |
| Java, first port | 1 | 9 records, then a stack trace | 5 records | empty | empty |

A second set leaves out everything the first port cannot read (`parallel clean`): only digits in account numbers,
no umlauts, valid dates, no closing date of 99999999. Then the first port runs to the end with the same return code
and the same rejects, and **11,618 of 20,000 accounts have a different balance**. The largest difference is 0.22
EUR, the sum of all differences is -21.55 EUR on 691,752.72 EUR of credit interest. The posting file and the
protocol differ as well; the reject file is identical.

## How the finished version does it

**A field has a size, and storing cuts to it.** `Pic` is the PICTURE of a numeric field. Every number the program
keeps goes through it:

```java
private static final Pic DAYS = Pic.unsigned(3, 0);          // WS-DAYS      PIC 9(3)
private static final Pic NUMBER = Pic.signed(11, 0);         // WS-NUM       PIC S9(11)
private static final Pic AMOUNT = Pic.signed(7, 2);          // WS-INT-CR .. PIC S9(7)V99

BigDecimal days = DAYS.store(new BigDecimal(difference));
BigDecimal number = NUMBER.store(balance.multiply(days).divide(HUNDRED));
```

`store` cuts the digits behind the last decimal place, cuts the digits in front of the first one, and drops the
sign of a field without `S`. `storeRounded` is `COMPUTE ... ROUNDED`.

**A record is 80 bytes, not an object.** `AccountRecord` wraps the bytes read from the file and changes three packed
fields in place. The name is never decoded, so it cannot be encoded differently on the way out.

**A date is a number.** 99999999, 00000000 and 20260631 are all in the master. The old program compares and takes
them apart as numbers, and so does the new one.

**Keys are compared as the host compares them.** `HostFormat.compareKeys` compares the EBCDIC bytes of the keys.

**Inherited behavior is marked, not fixed.** The unsigned number of days and the posting number that starts again
after 9999 carry a comment that begins with "Inherited". The new run has to write the old files during the
parallel run. Whether a value date before the last closing should earn interest twice is a question for the people
who own the figures, to be answered after the switch and as a change of its own.

**The files of the host.** With `INTRUN_ENCODING=ebcdic` the Java version reads text in code page 273 and zoned
numbers with the sign in the upper half of the last byte. The contract runs a second time with files written that
way by the test.

## What is verified, and what is not

Verified in the build ([workflow](../../.github/workflows/case-30-cobol-to-java.yml), ubuntu-24.04, GnuCOBOL
3.1.2, Temurin 21.0.13):

| Check | Result |
|---|---|
| Contract, COBOL program compiled with GnuCOBOL | 26 / 26 |
| Contract, first port | 15 / 26 |
| Contract, finished Java version | 26 / 26 |
| Contract, finished Java version, EBCDIC files | 26 / 26 |
| Parallel run on 20,000 accounts, COBOL and finished Java version | four files identical |
| Parallel run, COBOL and the same COBOL compiled with `-farithmetic-osvs` | four files identical |

The build is green only if the first port fails exactly the eleven checks above, stops the full parallel run with
exit code 1, and produces different balances on the clean set.

Not verified:

- **A mainframe.** The COBOL program never ran under z/OS and was never compiled with IBM Enterprise COBOL.
  GnuCOBOL with `-std=ibm` follows the IBM dialect, but it is another compiler and another runtime. The contract
  proves that the Java version does what this COBOL source does under GnuCOBOL.
- **Intermediate results.** How many digits a compiler keeps inside a `COMPUTE` with a division depends on the
  compiler and its options. The program stores every intermediate result that matters in a field of its own, and
  the formulas are such that more digits inside cannot change a result that is cut or rounded to the cent. GnuCOBOL
  warns at two statements that the precision could change with the arithmetic of the older compilers; compiled
  that way, the program writes the same four files for the 20,000 accounts. That is evidence, not proof, for the
  IBM compiler.
- **Fields the program does not test.** A packed field that does not hold a packed number ends a run on the host
  with a data exception (S0C7). GnuCOBOL and the Java version each do something else, and none of the three was
  compared. The same goes for the sign F in a packed field, which the Java version reads as positive, and for
  what compiler options such as `NUMPROC` and `TRUNC` change.
- **Real EBCDIC files.** The EBCDIC files of the second contract run were written by the test, from its own
  reading of the record layouts and of code page 273. No file came from a host. The card is read as text of the
  machine the program runs on.
- **Everything around the program.** JCL, the sort step in front of the run, restart after an abend, generation
  data groups, the scheduler that reads the return code. VSAM, DB2, CICS and IMS do not occur.
- **A real code base.** One program of 362 lines. No `CALL` to other programs, no `REDEFINES` over records of
  different types, no `OCCURS DEPENDING ON`, no `GO TO`, no `PERFORM THRU`, no `ALTER`.
- **Automatic translation.** `first-port/` was written by hand, the way a Java developer reads COBOL. No
  conversion tool was tried, and nothing here says what such a tool would produce.
- **Performance.** Both versions finish the 20,000 accounts in about a second on a build machine. That says
  nothing about a night's batch window on a host.

## Run it

GnuCOBOL 3 (`apt-get install gnucobol3`), JDK 21 with Maven, Python 3.

```bash
./run.sh before                      # 26 / 26
./run.sh first-port                  # 15 / 26
./run.sh after                       # 26 / 26
./run.sh after ebcdic                # 26 / 26, files as they lie on the host
./run.sh after parallel              # 20,000 accounts, four files identical
./run.sh first-port parallel         # stops at the tenth record
./run.sh first-port parallel clean   # 11,618 balances differ
./run.sh before parallel             # COBOL against COBOL with -farithmetic-osvs
```

## Case pages

- English: https://legacymodernizationhub.com/cases/cobol-to-java-migration/
- German: https://legacy-modernisierung.de/fallbeispiele/cobol-zu-java-migration/
