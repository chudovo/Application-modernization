       IDENTIFICATION DIVISION.
       PROGRAM-ID.    INTRUN.
       AUTHOR.        SAVINGS-IT.
       DATE-WRITTEN.  1994-03-14.
      *----------------------------------------------------------------
      * INTRUN   QUARTERLY INTEREST RUN FOR SAVINGS AND CURRENT ACCOUNTS
      *
      * IN   SYSIN    CARD: LAST CLOSING (1-8), THIS CLOSING (9-16)
      *      ACCTIN   ACCOUNT MASTER, SORTED BY ACCOUNT NUMBER
      *      TXNIN    TRANSACTIONS OF THE PERIOD, SORTED BY ACCOUNT
      *               NUMBER AND VALUE DATE
      * OUT  ACCTOUT  ACCOUNT MASTER AFTER THE RUN
      *      GLOUT    POSTINGS FOR THE GENERAL LEDGER
      *      REJOUT   REJECTED TRANSACTIONS WITH REASON
      *      PRTOUT   PROTOCOL WITH CONTROL TOTALS
      *
      * RC   0  OK
      *      4  TRANSACTIONS WERE REJECTED
      *     12  ACCTIN OUT OF SEQUENCE, RUN STOPPED
      *     16  SYSIN CARD INVALID, NOTHING DONE
      *
      * 1994-03  KH   FIRST VERSION
      * 1998-11  KH   YEAR 2000: DATES WITH CENTURY
      * 2001-10  BRT  EURO
      * 2003-02  BRT  ACCT-CLOSED ZERO INSTEAD OF 99999999 FOR OPEN
      *               ACCOUNTS. OLD RECORDS ARE NOT CONVERTED.
      * 2008-12  MW   WITHHOLDING TAX 25 PCT AND SURCHARGE 5,5 PCT,
      *               EXEMPTION ORDER
      *----------------------------------------------------------------
       ENVIRONMENT DIVISION.
       CONFIGURATION SECTION.
       SOURCE-COMPUTER. IBM-390.
       OBJECT-COMPUTER. IBM-390
           PROGRAM COLLATING SEQUENCE IS HOST-SEQUENCE.
       SPECIAL-NAMES.
           ALPHABET HOST-SEQUENCE IS EBCDIC
           DECIMAL-POINT IS COMMA.
       INPUT-OUTPUT SECTION.
       FILE-CONTROL.
           SELECT ACCT-IN  ASSIGN TO ACCTIN
                  FILE STATUS IS FS-ACCT-IN.
           SELECT TXN-IN   ASSIGN TO TXNIN
                  FILE STATUS IS FS-TXN-IN.
           SELECT ACCT-OUT ASSIGN TO ACCTOUT.
           SELECT GL-OUT   ASSIGN TO GLOUT.
           SELECT REJ-OUT  ASSIGN TO REJOUT.
           SELECT PRT-OUT  ASSIGN TO PRTOUT
                  ORGANIZATION IS LINE SEQUENTIAL.

       DATA DIVISION.
       FILE SECTION.
       FD  ACCT-IN  RECORDING MODE IS F.
       01  ACCT-REC.
           COPY ACCTREC.
       FD  TXN-IN   RECORDING MODE IS F.
       01  TXN-REC.
           COPY TXNREC.
       FD  ACCT-OUT RECORDING MODE IS F.
       01  ACCT-OUT-REC            PIC X(80).
       FD  GL-OUT   RECORDING MODE IS F.
       01  GL-REC.
           COPY GLREC.
       FD  REJ-OUT  RECORDING MODE IS F.
       01  REJ-REC.
           05  REJ-TXN             PIC X(40).
           05  REJ-REASON          PIC X(2).
       FD  PRT-OUT.
       01  PRT-LINE                PIC X(60).

       WORKING-STORAGE SECTION.
       01  FS-ACCT-IN              PIC XX.
       01  FS-TXN-IN               PIC XX.
       01  SWITCHES.
           05  SW-ACCT-EOF         PIC X       VALUE 'N'.
               88  ACCT-EOF                    VALUE 'Y'.
           05  SW-TXN-EOF          PIC X       VALUE 'N'.
               88  TXN-EOF                     VALUE 'Y'.

       01  PARM-CARD.
           05  PARM-FROM           PIC 9(8).
           05  PARM-TO             PIC 9(8).
           05  FILLER              PIC X(64).

       01  WS-PREV-ACCT-NO         PIC X(10)   VALUE LOW-VALUES.
       01  WS-BAL                  PIC S9(9)V99 COMP-3.
       01  WS-FROM                 PIC 9(8).
       01  WS-TO                   PIC 9(8).

       01  WS-DATE-1.
           05  WS-D1-YYYY          PIC 9(4).
           05  WS-D1-MM            PIC 9(2).
           05  WS-D1-DD            PIC 9(2).
       01  WS-DATE-1-N REDEFINES WS-DATE-1 PIC 9(8).
       01  WS-DATE-2.
           05  WS-D2-YYYY          PIC 9(4).
           05  WS-D2-MM            PIC 9(2).
           05  WS-D2-DD            PIC 9(2).
       01  WS-DATE-2-N REDEFINES WS-DATE-2 PIC 9(8).
       01  WS-DAYS                 PIC 9(3).

       01  WS-NUM                  PIC S9(11)  COMP-3.
       01  WS-NUM-CR               PIC S9(11)  COMP-3.
       01  WS-NUM-DR               PIC S9(11)  COMP-3.
       01  WS-INT-CR               PIC S9(7)V99 COMP-3.
       01  WS-INT-DR               PIC S9(7)V99 COMP-3.
       01  WS-TAXABLE              PIC S9(7)V99 COMP-3.
       01  WS-TAX                  PIC S9(7)V99 COMP-3.
       01  WS-SOLI                 PIC S9(7)V99 COMP-3.
       01  WS-GL-SEQ               PIC 9(4)    VALUE ZERO.
       01  WS-GL-CODE              PIC X(2).
       01  WS-GL-AMOUNT            PIC S9(7)V99 COMP-3.
       01  WS-REASON               PIC X(2).

      *    PRODUCT, CREDIT RATE, DEBIT RATE (PERCENT PER YEAR, 4 DEC.)
       01  PRODUCT-VALUES.
           05  FILLER              PIC X(15)   VALUE 'SPB012500000000'.
           05  FILLER              PIC X(15)   VALUE 'TAG021000000000'.
           05  FILLER              PIC X(15)   VALUE 'GIR000000117500'.
           05  FILLER              PIC X(15)   VALUE '***005000125000'.
       01  PRODUCT-TABLE REDEFINES PRODUCT-VALUES.
           05  PROD-ENTRY          OCCURS 4 INDEXED BY PX.
               10  PROD-CODE       PIC X(3).
               10  PROD-CR-RATE    PIC 9(2)V9(4).
               10  PROD-DR-RATE    PIC 9(2)V9(4).

       01  TOTALS.
           05  TOT-ACCOUNTS        PIC 9(7)    VALUE ZERO.
           05  TOT-APPLIED         PIC 9(7)    VALUE ZERO.
           05  TOT-REJECTED        PIC 9(7)    VALUE ZERO.
           05  TOT-POSTINGS        PIC 9(7)    VALUE ZERO.
           05  TOT-INT-CR          PIC S9(11)V99 COMP-3 VALUE ZERO.
           05  TOT-INT-DR          PIC S9(11)V99 COMP-3 VALUE ZERO.
           05  TOT-TAX             PIC S9(11)V99 COMP-3 VALUE ZERO.
           05  TOT-SOLI            PIC S9(11)V99 COMP-3 VALUE ZERO.

       01  PL-HEADER.
           05  FILLER              PIC X(25)
                                   VALUE 'INTRUN  INTEREST RUN FROM'.
           05  FILLER              PIC X       VALUE SPACE.
           05  PL-FROM             PIC 9(8).
           05  FILLER              PIC X(4)    VALUE ' TO '.
           05  PL-TO               PIC 9(8).
       01  PL-COUNT.
           05  PL-COUNT-TEXT       PIC X(24).
           05  PL-COUNT-N          PIC Z.ZZZ.ZZ9.
       01  PL-AMOUNT.
           05  PL-AMOUNT-TEXT      PIC X(24).
           05  PL-AMOUNT-N         PIC ZZ.ZZZ.ZZZ.ZZ9,99-.

       PROCEDURE DIVISION.
       MAIN-CONTROL.
           ACCEPT PARM-CARD FROM SYSIN
           IF PARM-FROM NOT NUMERIC OR PARM-TO NOT NUMERIC
              OR PARM-FROM NOT < PARM-TO
               DISPLAY 'INTRUN  SYSIN CARD INVALID: ' PARM-CARD (1:16)
               MOVE 16 TO RETURN-CODE
               STOP RUN
           END-IF
           OPEN INPUT  ACCT-IN TXN-IN
                OUTPUT ACCT-OUT GL-OUT REJ-OUT PRT-OUT
           PERFORM READ-ACCT
           PERFORM READ-TXN
           PERFORM PROCESS-ACCOUNT UNTIL ACCT-EOF
           PERFORM UNTIL TXN-EOF
               MOVE 'NA' TO WS-REASON
               PERFORM REJECT-TXN
               PERFORM READ-TXN
           END-PERFORM
           PERFORM WRITE-PROTOCOL
           CLOSE ACCT-IN TXN-IN ACCT-OUT GL-OUT REJ-OUT PRT-OUT
           IF TOT-REJECTED > ZERO
               MOVE 4 TO RETURN-CODE
           END-IF
           STOP RUN.

       READ-ACCT.
           READ ACCT-IN
               AT END
                   SET ACCT-EOF TO TRUE
               NOT AT END
                   IF ACCT-NO NOT > WS-PREV-ACCT-NO
                       DISPLAY 'INTRUN  ACCTIN OUT OF SEQUENCE AT '
                               ACCT-NO
                       CLOSE ACCT-IN TXN-IN ACCT-OUT GL-OUT REJ-OUT
                             PRT-OUT
                       MOVE 12 TO RETURN-CODE
                       STOP RUN
                   END-IF
                   MOVE ACCT-NO TO WS-PREV-ACCT-NO
                   ADD 1 TO TOT-ACCOUNTS
           END-READ.

       READ-TXN.
           READ TXN-IN
               AT END SET TXN-EOF TO TRUE
           END-READ.

       PROCESS-ACCOUNT.
      *    TRANSACTIONS IN FRONT OF THIS ACCOUNT HAVE NO ACCOUNT
           PERFORM UNTIL TXN-EOF OR TXN-ACCT-NO NOT < ACCT-NO
               MOVE 'NA' TO WS-REASON
               PERFORM REJECT-TXN
               PERFORM READ-TXN
           END-PERFORM
           IF ACCT-IS-CLOSED
               PERFORM UNTIL TXN-EOF OR TXN-ACCT-NO NOT = ACCT-NO
                   MOVE 'CL' TO WS-REASON
                   PERFORM REJECT-TXN
                   PERFORM READ-TXN
               END-PERFORM
           ELSE
               PERFORM INTEREST-FOR-ACCOUNT
           END-IF
           WRITE ACCT-OUT-REC FROM ACCT-REC
           PERFORM READ-ACCT.

       INTEREST-FOR-ACCOUNT.
           MOVE ACCT-BALANCE TO WS-BAL
           MOVE ZERO TO WS-NUM-CR WS-NUM-DR
           MOVE PARM-FROM TO WS-FROM
           IF ACCT-OPENED > PARM-FROM
               MOVE ACCT-OPENED TO WS-FROM
           END-IF
           MOVE PARM-TO TO WS-TO
           IF ACCT-CLOSED NOT = ZERO AND ACCT-CLOSED < PARM-TO
               MOVE ACCT-CLOSED TO WS-TO
           END-IF
           MOVE WS-FROM TO WS-DATE-1-N
           PERFORM UNTIL TXN-EOF OR TXN-ACCT-NO NOT = ACCT-NO
               EVALUATE TRUE
                   WHEN TXN-AMOUNT NOT NUMERIC
                       MOVE 'AM' TO WS-REASON
                       PERFORM REJECT-TXN
                   WHEN TXN-VALUE-DATE NOT NUMERIC
                       MOVE 'DT' TO WS-REASON
                       PERFORM REJECT-TXN
                   WHEN OTHER
                       MOVE TXN-VALUE-DATE TO WS-DATE-2-N
                       PERFORM INTEREST-NUMBER
                       ADD TXN-AMOUNT TO WS-BAL
                       MOVE WS-DATE-2 TO WS-DATE-1
                       ADD 1 TO TOT-APPLIED
               END-EVALUATE
               PERFORM READ-TXN
           END-PERFORM
           MOVE WS-TO TO WS-DATE-2-N
           PERFORM INTEREST-NUMBER

           SET PX TO 1
           SEARCH PROD-ENTRY
               AT END SET PX TO 4
               WHEN PROD-CODE (PX) = ACCT-PRODUCT
                   CONTINUE
           END-SEARCH
           COMPUTE WS-INT-CR = WS-NUM-CR * PROD-CR-RATE (PX) / 360
           COMPUTE WS-INT-DR ROUNDED =
                   WS-NUM-DR * PROD-DR-RATE (PX) / 360

           MOVE ZERO TO WS-TAXABLE WS-TAX WS-SOLI
           IF WS-INT-CR > ACCT-EXEMPT-LEFT
               COMPUTE WS-TAXABLE = WS-INT-CR - ACCT-EXEMPT-LEFT
               MOVE ZERO TO ACCT-EXEMPT-LEFT
           ELSE
               SUBTRACT WS-INT-CR FROM ACCT-EXEMPT-LEFT
           END-IF
           COMPUTE WS-TAX  = WS-TAXABLE * 25 / 100
           COMPUTE WS-SOLI = WS-TAX * 5,5 / 100

           COMPUTE ACCT-BALANCE =
                   WS-BAL + WS-INT-CR + WS-INT-DR - WS-TAX - WS-SOLI
           ADD WS-INT-CR TO ACCT-INT-YTD

           IF WS-INT-CR NOT = ZERO
               MOVE 'ZH' TO WS-GL-CODE
               MOVE WS-INT-CR TO WS-GL-AMOUNT
               PERFORM WRITE-POSTING
           END-IF
           IF WS-INT-DR NOT = ZERO
               MOVE 'ZS' TO WS-GL-CODE
               MOVE WS-INT-DR TO WS-GL-AMOUNT
               PERFORM WRITE-POSTING
           END-IF
           IF WS-TAX NOT = ZERO
               MOVE 'KE' TO WS-GL-CODE
               COMPUTE WS-GL-AMOUNT = ZERO - WS-TAX
               PERFORM WRITE-POSTING
           END-IF
           IF WS-SOLI NOT = ZERO
               MOVE 'SO' TO WS-GL-CODE
               COMPUTE WS-GL-AMOUNT = ZERO - WS-SOLI
               PERFORM WRITE-POSTING
           END-IF
           ADD WS-INT-CR TO TOT-INT-CR
           ADD WS-INT-DR TO TOT-INT-DR
           ADD WS-TAX    TO TOT-TAX
           ADD WS-SOLI   TO TOT-SOLI.

      *    INTEREST NUMBER FOR THE DAYS FROM WS-DATE-1 TO WS-DATE-2,
      *    A MONTH HAS 30 DAYS AND A YEAR 360
       INTEREST-NUMBER.
           IF WS-D1-DD > 30
               MOVE 30 TO WS-D1-DD
           END-IF
           IF WS-D2-DD > 30
               MOVE 30 TO WS-D2-DD
           END-IF
           COMPUTE WS-DAYS = (WS-D2-YYYY - WS-D1-YYYY) * 360
                           + (WS-D2-MM   - WS-D1-MM)   * 30
                           + (WS-D2-DD   - WS-D1-DD)
           COMPUTE WS-NUM = WS-BAL * WS-DAYS / 100
           IF WS-BAL < ZERO
               ADD WS-NUM TO WS-NUM-DR
           ELSE
               ADD WS-NUM TO WS-NUM-CR
           END-IF.

       WRITE-POSTING.
           ADD 1 TO WS-GL-SEQ
           MOVE SPACES       TO GL-REC
           MOVE WS-GL-SEQ    TO GL-SEQ
           MOVE WS-GL-CODE   TO GL-CODE
           MOVE WS-GL-AMOUNT TO GL-AMOUNT
           MOVE ACCT-BRANCH TO GL-BRANCH
           MOVE ACCT-NO     TO GL-ACCT-NO
           MOVE PARM-TO     TO GL-VALUE-DATE
           WRITE GL-REC
           ADD 1 TO TOT-POSTINGS.

       REJECT-TXN.
           MOVE TXN-REC   TO REJ-TXN
           MOVE WS-REASON TO REJ-REASON
           WRITE REJ-REC
           ADD 1 TO TOT-REJECTED.

       WRITE-PROTOCOL.
           MOVE PARM-FROM TO PL-FROM
           MOVE PARM-TO   TO PL-TO
           WRITE PRT-LINE FROM PL-HEADER
           MOVE 'ACCOUNTS READ'         TO PL-COUNT-TEXT
           MOVE TOT-ACCOUNTS            TO PL-COUNT-N
           WRITE PRT-LINE FROM PL-COUNT
           MOVE 'TRANSACTIONS APPLIED'  TO PL-COUNT-TEXT
           MOVE TOT-APPLIED             TO PL-COUNT-N
           WRITE PRT-LINE FROM PL-COUNT
           MOVE 'TRANSACTIONS REJECTED' TO PL-COUNT-TEXT
           MOVE TOT-REJECTED            TO PL-COUNT-N
           WRITE PRT-LINE FROM PL-COUNT
           MOVE 'POSTINGS WRITTEN'      TO PL-COUNT-TEXT
           MOVE TOT-POSTINGS            TO PL-COUNT-N
           WRITE PRT-LINE FROM PL-COUNT
           MOVE 'CREDIT INTEREST'       TO PL-AMOUNT-TEXT
           MOVE TOT-INT-CR              TO PL-AMOUNT-N
           WRITE PRT-LINE FROM PL-AMOUNT
           MOVE 'DEBIT INTEREST'        TO PL-AMOUNT-TEXT
           MOVE TOT-INT-DR              TO PL-AMOUNT-N
           WRITE PRT-LINE FROM PL-AMOUNT
           MOVE 'WITHHOLDING TAX'       TO PL-AMOUNT-TEXT
           MOVE TOT-TAX                 TO PL-AMOUNT-N
           WRITE PRT-LINE FROM PL-AMOUNT
           MOVE 'SOLIDARITY SURCHARGE'  TO PL-AMOUNT-TEXT
           MOVE TOT-SOLI                TO PL-AMOUNT-N
           WRITE PRT-LINE FROM PL-AMOUNT.
