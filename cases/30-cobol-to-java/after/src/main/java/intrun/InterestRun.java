package intrun;

import java.io.BufferedInputStream;
import java.io.BufferedOutputStream;
import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.io.PrintWriter;
import java.math.BigDecimal;
import java.math.RoundingMode;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Map;

/**
 * INTRUN, the quarterly interest run.
 *
 * The files are found the way the job finds them: DD name ACCTIN is the environment variable DD_ACCTIN.
 * The exit code is the return code of the step: 0, 4 (transactions rejected), 12 (master out of sequence),
 * 16 (card invalid).
 *
 * Where a comment says "inherited", the old program does something nobody would specify today. It is kept
 * because the new run has to produce the old files during the parallel run; each one is a decision to take
 * afterwards, on its own, with the people who own the figures.
 */
public final class InterestRun {
    // The working fields of the COBOL program with the sizes they had there.
    private static final Pic DAYS = Pic.unsigned(3, 0);          // WS-DAYS      PIC 9(3)
    private static final Pic NUMBER = Pic.signed(11, 0);         // WS-NUM       PIC S9(11)
    private static final Pic AMOUNT = Pic.signed(7, 2);          // WS-INT-CR .. PIC S9(7)V99
    private static final Pic GL_SEQ = Pic.unsigned(4, 0);        // WS-GL-SEQ    PIC 9(4)
    private static final Pic DATE = Pic.unsigned(8, 0);
    private static final Pic TOTAL = Pic.signed(11, 2);          // TOT-INT-CR .. PIC S9(11)V99
    private static final Pic COUNT = Pic.unsigned(7, 0);         // TOT-ACCOUNTS .. PIC 9(7)

    private static final BigDecimal HUNDRED = new BigDecimal(100);
    private static final BigDecimal DAYS_OF_YEAR = new BigDecimal(360);
    private static final BigDecimal TAX_PERCENT = new BigDecimal("25");
    private static final BigDecimal SURCHARGE_PERCENT = new BigDecimal("5.5");

    /** Product: credit rate and debit rate, percent per year. */
    private record Rates(BigDecimal credit, BigDecimal debit) { }
    private static final Map<String, Rates> PRODUCTS = Map.of(
            "SPB", new Rates(new BigDecimal("1.2500"), new BigDecimal("0.0000")),
            "TAG", new Rates(new BigDecimal("2.1000"), new BigDecimal("0.0000")),
            "GIR", new Rates(new BigDecimal("0.0000"), new BigDecimal("11.7500")));
    private static final Rates DEFAULT_RATES = new Rates(new BigDecimal("0.5000"), new BigDecimal("12.5000"));

    private final HostFormat format = HostFormat.fromEnvironment();

    private InputStream acctIn, txnIn;
    private OutputStream acctOut, glOut, rejOut;
    private PrintWriter prtOut;

    private int parmFrom, parmTo;
    private AccountRecord account;
    private TransactionRecord txn;
    private String previousAccountNo;

    private BigDecimal balance, numbersCredit, numbersDebit;
    private int date1;
    private BigDecimal glSeq = BigDecimal.ZERO;

    private BigDecimal totAccounts = BigDecimal.ZERO, totApplied = BigDecimal.ZERO, totRejected = BigDecimal.ZERO,
            totPostings = BigDecimal.ZERO;
    private BigDecimal totCredit = BigDecimal.ZERO, totDebit = BigDecimal.ZERO, totTax = BigDecimal.ZERO,
            totSoli = BigDecimal.ZERO;

    public static void main(String[] args) throws IOException {
        System.exit(new InterestRun().run());
    }

    private int run() throws IOException {
        String card = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.ISO_8859_1)).readLine();
        card = String.format("%-16s", card == null ? "" : card).substring(0, 16);
        if (!card.chars().allMatch(c -> c >= '0' && c <= '9')
                || Integer.parseInt(card, 0, 8, 10) >= Integer.parseInt(card, 8, 16, 10)) {
            System.out.println("INTRUN  SYSIN CARD INVALID: " + card);
            return 16;
        }
        parmFrom = Integer.parseInt(card, 0, 8, 10);
        parmTo = Integer.parseInt(card, 8, 16, 10);

        acctIn = new BufferedInputStream(Files.newInputStream(dd("ACCTIN")));
        txnIn = new BufferedInputStream(Files.newInputStream(dd("TXNIN")));
        acctOut = new BufferedOutputStream(Files.newOutputStream(dd("ACCTOUT")));
        glOut = new BufferedOutputStream(Files.newOutputStream(dd("GLOUT")));
        rejOut = new BufferedOutputStream(Files.newOutputStream(dd("REJOUT")));
        prtOut = new PrintWriter(Files.newBufferedWriter(dd("PRTOUT"), format.charset));
        try {
            if (!readAccount()) return 12;
            readTxn();
            while (account != null) {
                if (!processAccount()) return 12;
            }
            while (txn != null) {
                reject("NA");
                readTxn();
            }
            writeProtocol();
        } finally {
            acctIn.close(); txnIn.close(); acctOut.close(); glOut.close(); rejOut.close(); prtOut.close();
        }
        return totRejected.signum() > 0 ? 4 : 0;
    }

    private static Path dd(String name) {
        return Path.of(System.getenv("DD_" + name));
    }

    /** READ-ACCT. False: the file is out of sequence. */
    private boolean readAccount() throws IOException {
        byte[] rec = acctIn.readNBytes(AccountRecord.LENGTH);
        if (rec.length < AccountRecord.LENGTH) {
            account = null;
            return true;
        }
        account = new AccountRecord(rec, format);
        if (previousAccountNo != null && format.compareKeys(account.no(), previousAccountNo) <= 0) {
            System.out.println("INTRUN  ACCTIN OUT OF SEQUENCE AT " + account.no());
            return false;
        }
        previousAccountNo = account.no();
        totAccounts = COUNT.store(totAccounts.add(BigDecimal.ONE));
        return true;
    }

    private void readTxn() throws IOException {
        byte[] rec = txnIn.readNBytes(TransactionRecord.LENGTH);
        txn = rec.length < TransactionRecord.LENGTH ? null : new TransactionRecord(rec, format);
    }

    private boolean processAccount() throws IOException {
        // transactions in front of this account have no account
        while (txn != null && format.compareKeys(txn.accountNo(), account.no()) < 0) {
            reject("NA");
            readTxn();
        }
        if (account.isClosed()) {
            while (txn != null && txn.accountNo().equals(account.no())) {
                reject("CL");
                readTxn();
            }
        } else {
            interestForAccount();
        }
        acctOut.write(account.bytes);
        return readAccount();
    }

    private void interestForAccount() throws IOException {
        balance = account.balance();
        numbersCredit = BigDecimal.ZERO;
        numbersDebit = BigDecimal.ZERO;
        int from = Math.max(account.opened(), parmFrom);
        // Open accounts carry 00000000, those opened before 2003 carry 99999999. Compared as numbers, the
        // second kind needs no rule of its own.
        int to = account.closed() != 0 && account.closed() < parmTo ? account.closed() : parmTo;
        date1 = from;
        while (txn != null && txn.accountNo().equals(account.no())) {
            if (!txn.amountIsNumeric()) {
                reject("AM");
            } else if (!txn.valueDateIsNumeric()) {
                reject("DT");
            } else {
                interestNumber(txn.valueDate());
                balance = AccountRecord.BALANCE.store(balance.add(txn.amount()));
                date1 = txn.valueDate();
                totApplied = COUNT.store(totApplied.add(BigDecimal.ONE));
            }
            readTxn();
        }
        interestNumber(to);

        Rates rates = PRODUCTS.getOrDefault(account.product(), DEFAULT_RATES);
        // Credit interest is cut to the cent, debit interest is rounded: COMPUTE without and with ROUNDED.
        BigDecimal interestCredit = AMOUNT.store(perYear(numbersCredit.multiply(rates.credit())));
        BigDecimal interestDebit = AMOUNT.storeRounded(perYear(numbersDebit.multiply(rates.debit())));

        BigDecimal taxable = BigDecimal.ZERO;
        if (interestCredit.compareTo(account.exemptLeft()) > 0) {
            taxable = AMOUNT.store(interestCredit.subtract(account.exemptLeft()));
            account.exemptLeft(BigDecimal.ZERO);
        } else {
            account.exemptLeft(account.exemptLeft().subtract(interestCredit));
        }
        // Tax and surcharge are cut to the cent, and the surcharge is taken from the tax already cut.
        BigDecimal tax = AMOUNT.store(taxable.multiply(TAX_PERCENT).divide(HUNDRED));
        BigDecimal soli = AMOUNT.store(tax.multiply(SURCHARGE_PERCENT).divide(HUNDRED));

        account.balance(balance.add(interestCredit).add(interestDebit).subtract(tax).subtract(soli));
        account.interestYtd(account.interestYtd().add(interestCredit));

        if (interestCredit.signum() != 0) writePosting("ZH", interestCredit);
        if (interestDebit.signum() != 0) writePosting("ZS", interestDebit);
        if (tax.signum() != 0) writePosting("KE", tax.negate());
        if (soli.signum() != 0) writePosting("SO", soli.negate());
        totCredit = TOTAL.store(totCredit.add(interestCredit));
        totDebit = TOTAL.store(totDebit.add(interestDebit));
        totTax = TOTAL.store(totTax.add(tax));
        totSoli = TOTAL.store(totSoli.add(soli));
    }

    private static BigDecimal perYear(BigDecimal value) {
        return value.divide(DAYS_OF_YEAR, 12, RoundingMode.DOWN);
    }

    /**
     * INTEREST-NUMBER: balance times days by 100, for the days from date1 to date2. A month has 30 days and
     * a year 360, and a date is taken apart as a number: 31.06. and 30.02. occur in the data and count.
     */
    private void interestNumber(int date2) {
        int d1 = Math.min(date1 % 100, 30);
        int d2 = Math.min(date2 % 100, 30);
        int difference = (date2 / 10000 - date1 / 10000) * 360
                + (date2 / 100 % 100 - date1 / 100 % 100) * 30
                + (d2 - d1);
        // Inherited: the number of days has no sign. A value date before the last closing gives a negative
        // difference, and the old program counts it as that many days of interest.
        BigDecimal days = DAYS.store(new BigDecimal(difference));
        // An interest number is a whole number: the fraction is cut for every stretch of days, not at the end.
        BigDecimal number = NUMBER.store(balance.multiply(days).divide(HUNDRED));
        if (balance.signum() < 0) {
            numbersDebit = NUMBER.store(numbersDebit.add(number));
        } else {
            numbersCredit = NUMBER.store(numbersCredit.add(number));
        }
    }

    /**
     * GLREC, a posting for the general ledger, 40 bytes: branch X(3), number 9(4), account X(10), code X(2),
     * amount S9(7)V99 zoned, value date 9(8), four blanks.
     */
    private void writePosting(String code, BigDecimal amount) throws IOException {
        // Inherited: four digits. After 9999 the number starts again at 0000; the ledger import expects that.
        glSeq = GL_SEQ.store(glSeq.add(BigDecimal.ONE));
        byte[] rec = new byte[40];
        format.putText(rec, 0, 3, account.branch());
        format.putZoned(rec, 3, GL_SEQ, glSeq);
        format.putText(rec, 7, 10, account.no());
        format.putText(rec, 17, 2, code);
        format.putZoned(rec, 19, AMOUNT, amount);
        format.putZoned(rec, 28, DATE, new BigDecimal(parmTo));
        format.putText(rec, 36, 4, "");
        glOut.write(rec);
        totPostings = COUNT.store(totPostings.add(BigDecimal.ONE));
    }

    private void reject(String reason) throws IOException {
        byte[] rec = new byte[42];
        System.arraycopy(txn.bytes, 0, rec, 0, 40);
        format.putText(rec, 40, 2, reason);
        rejOut.write(rec);
        totRejected = COUNT.store(totRejected.add(BigDecimal.ONE));
    }

    private void writeProtocol() {
        line(String.format("INTRUN  INTEREST RUN FROM %08d TO %08d", parmFrom, parmTo));
        line(String.format("%-24s%s", "ACCOUNTS READ", Edited.count(totAccounts)));
        line(String.format("%-24s%s", "TRANSACTIONS APPLIED", Edited.count(totApplied)));
        line(String.format("%-24s%s", "TRANSACTIONS REJECTED", Edited.count(totRejected)));
        line(String.format("%-24s%s", "POSTINGS WRITTEN", Edited.count(totPostings)));
        line(String.format("%-24s%s", "CREDIT INTEREST", Edited.amount(totCredit)));
        line(String.format("%-24s%s", "DEBIT INTEREST", Edited.amount(totDebit)));
        line(String.format("%-24s%s", "WITHHOLDING TAX", Edited.amount(totTax)));
        line(String.format("%-24s%s", "SOLIDARITY SURCHARGE", Edited.amount(totSoli)));
    }

    private void line(String text) {
        prtOut.print(text.stripTrailing());
        prtOut.print('\n');
    }
}
