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
import java.time.LocalDate;
import java.util.Locale;
import java.util.Map;

/**
 * INTRUN, the quarterly interest run, translated from COBOL paragraph by paragraph.
 * The files are found the way the job finds them: DD name ACCTIN is the environment variable DD_ACCTIN.
 */
public final class InterestRun {
    private static final BigDecimal HUNDRED = new BigDecimal(100);
    private static final BigDecimal DAYS_OF_YEAR = new BigDecimal(360);

    /** Product: credit rate and debit rate, percent per year. */
    private record Rates(BigDecimal credit, BigDecimal debit) { }
    private static final Map<String, Rates> PRODUCTS = Map.of(
            "SPB", new Rates(new BigDecimal("1.2500"), new BigDecimal("0.0000")),
            "TAG", new Rates(new BigDecimal("2.1000"), new BigDecimal("0.0000")),
            "GIR", new Rates(new BigDecimal("0.0000"), new BigDecimal("11.7500")));
    private static final Rates DEFAULT_RATES = new Rates(new BigDecimal("0.5000"), new BigDecimal("12.5000"));

    private InputStream acctIn, txnIn;
    private OutputStream acctOut, glOut, rejOut;
    private PrintWriter prtOut;

    private LocalDate parmFrom, parmTo;
    private Account account;
    private Transaction txn;
    private String previousAccountNo = "";

    private BigDecimal balance, numbersCredit, numbersDebit;
    private LocalDate date1;
    private int glSeq;

    private int totAccounts, totApplied, totRejected, totPostings;
    private BigDecimal totCredit = BigDecimal.ZERO, totDebit = BigDecimal.ZERO, totTax = BigDecimal.ZERO, totSoli = BigDecimal.ZERO;

    public static void main(String[] args) throws IOException {
        System.exit(new InterestRun().run());
    }

    private int run() throws IOException {
        String card = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.ISO_8859_1)).readLine();
        if (card == null || card.length() < 16 || !Numbers.isDigits(card.substring(0, 16))
                || card.substring(0, 8).compareTo(card.substring(8, 16)) >= 0) {
            System.out.println("INTRUN  SYSIN CARD INVALID: " + card);
            return 16;
        }
        parmFrom = Numbers.date(card.substring(0, 8));
        parmTo = Numbers.date(card.substring(8, 16));

        acctIn = new BufferedInputStream(Files.newInputStream(dd("ACCTIN")));
        txnIn = new BufferedInputStream(Files.newInputStream(dd("TXNIN")));
        acctOut = new BufferedOutputStream(Files.newOutputStream(dd("ACCTOUT")));
        glOut = new BufferedOutputStream(Files.newOutputStream(dd("GLOUT")));
        rejOut = new BufferedOutputStream(Files.newOutputStream(dd("REJOUT")));
        prtOut = new PrintWriter(Files.newBufferedWriter(dd("PRTOUT"), StandardCharsets.ISO_8859_1));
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
        return totRejected > 0 ? 4 : 0;
    }

    private static Path dd(String name) {
        return Path.of(System.getenv("DD_" + name));
    }

    /** READ-ACCT. False: the file is out of sequence. */
    private boolean readAccount() throws IOException {
        byte[] rec = acctIn.readNBytes(Account.LENGTH);
        if (rec.length < Account.LENGTH) {
            account = null;
            return true;
        }
        account = Account.read(rec);
        if (account.no.compareTo(previousAccountNo) <= 0) {
            System.out.println("INTRUN  ACCTIN OUT OF SEQUENCE AT " + account.no);
            return false;
        }
        previousAccountNo = account.no;
        totAccounts++;
        return true;
    }

    private void readTxn() throws IOException {
        byte[] rec = txnIn.readNBytes(Transaction.LENGTH);
        txn = rec.length < Transaction.LENGTH ? null : new Transaction(rec);
    }

    private boolean processAccount() throws IOException {
        // transactions in front of this account have no account
        while (txn != null && txn.accountNo.compareTo(account.no) < 0) {
            reject("NA");
            readTxn();
        }
        if (account.isClosed()) {
            while (txn != null && txn.accountNo.equals(account.no)) {
                reject("CL");
                readTxn();
            }
        } else {
            interestForAccount();
        }
        acctOut.write(account.write());
        return readAccount();
    }

    private void interestForAccount() throws IOException {
        balance = account.balance;
        numbersCredit = BigDecimal.ZERO;
        numbersDebit = BigDecimal.ZERO;
        LocalDate from = account.opened.isAfter(parmFrom) ? account.opened : parmFrom;
        LocalDate to = account.closed != null && account.closed.isBefore(parmTo) ? account.closed : parmTo;
        date1 = from;
        while (txn != null && txn.accountNo.equals(account.no)) {
            if (!Numbers.isZoned(txn.amount)) {
                reject("AM");
            } else if (!Numbers.isDigits(txn.valueDate)) {
                reject("DT");
            } else {
                LocalDate date2 = Numbers.date(txn.valueDate);
                interestNumber(date2);
                balance = balance.add(Numbers.unzone(txn.amount, 2));
                date1 = date2;
                totApplied++;
            }
            readTxn();
        }
        interestNumber(to);

        Rates rates = PRODUCTS.getOrDefault(account.product, DEFAULT_RATES);
        BigDecimal interestCredit = numbersCredit.multiply(rates.credit()).divide(DAYS_OF_YEAR, 2, RoundingMode.HALF_UP);
        BigDecimal interestDebit = numbersDebit.multiply(rates.debit()).divide(DAYS_OF_YEAR, 2, RoundingMode.HALF_UP);

        BigDecimal taxable = BigDecimal.ZERO;
        if (interestCredit.compareTo(account.exemptLeft) > 0) {
            taxable = interestCredit.subtract(account.exemptLeft);
            account.exemptLeft = BigDecimal.ZERO;
        } else {
            account.exemptLeft = account.exemptLeft.subtract(interestCredit);
        }
        BigDecimal tax = taxable.multiply(new BigDecimal("25")).divide(HUNDRED, 2, RoundingMode.HALF_UP);
        BigDecimal soli = tax.multiply(new BigDecimal("5.5")).divide(HUNDRED, 2, RoundingMode.HALF_UP);

        account.balance = balance.add(interestCredit).add(interestDebit).subtract(tax).subtract(soli);
        account.interestYtd = account.interestYtd.add(interestCredit);

        if (interestCredit.signum() != 0) writePosting("ZH", interestCredit);
        if (interestDebit.signum() != 0) writePosting("ZS", interestDebit);
        if (tax.signum() != 0) writePosting("KE", tax.negate());
        if (soli.signum() != 0) writePosting("SO", soli.negate());
        totCredit = totCredit.add(interestCredit);
        totDebit = totDebit.add(interestDebit);
        totTax = totTax.add(tax);
        totSoli = totSoli.add(soli);
    }

    /** INTEREST-NUMBER: the days from date1 to date2, a month has 30 days and a year 360. */
    private void interestNumber(LocalDate date2) {
        int d1 = Math.min(date1.getDayOfMonth(), 30);
        int d2 = Math.min(date2.getDayOfMonth(), 30);
        int days = (date2.getYear() - date1.getYear()) * 360
                + (date2.getMonthValue() - date1.getMonthValue()) * 30
                + (d2 - d1);
        BigDecimal number = balance.multiply(new BigDecimal(days)).divide(HUNDRED);
        if (balance.signum() < 0) {
            numbersDebit = numbersDebit.add(number);
        } else {
            numbersCredit = numbersCredit.add(number);
        }
    }

    private void writePosting(String code, BigDecimal amount) throws IOException {
        glSeq++;
        String rec = String.format("%-3s%04d%-10s%-2s%s%s    ", account.branch, glSeq, account.no, code,
                Numbers.zone(amount, 9, 2), Numbers.date(parmTo));
        glOut.write(rec.getBytes(StandardCharsets.ISO_8859_1));
        totPostings++;
    }

    private void reject(String reason) throws IOException {
        rejOut.write(txn.record);
        rejOut.write(reason.getBytes(StandardCharsets.ISO_8859_1));
        totRejected++;
    }

    private void writeProtocol() {
        prtOut.println("INTRUN  INTEREST RUN FROM " + Numbers.date(parmFrom) + " TO " + Numbers.date(parmTo));
        count("ACCOUNTS READ", totAccounts);
        count("TRANSACTIONS APPLIED", totApplied);
        count("TRANSACTIONS REJECTED", totRejected);
        count("POSTINGS WRITTEN", totPostings);
        amount("CREDIT INTEREST", totCredit);
        amount("DEBIT INTEREST", totDebit);
        amount("WITHHOLDING TAX", totTax);
        amount("SOLIDARITY SURCHARGE", totSoli);
    }

    private void count(String text, int n) {
        prtOut.println(String.format(Locale.GERMANY, "%-24s%,9d", text, n));
    }

    private void amount(String text, BigDecimal value) {
        prtOut.println(String.format(Locale.GERMANY, "%-24s%,17.2f", text, value));
    }
}
