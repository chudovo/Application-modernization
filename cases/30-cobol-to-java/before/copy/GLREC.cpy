      *----------------------------------------------------------------
      * GLREC    POSTING FOR THE GENERAL LEDGER, 40 BYTES, FIXED
      *----------------------------------------------------------------
           05  GL-BRANCH           PIC X(3).
           05  GL-SEQ              PIC 9(4).
           05  GL-ACCT-NO          PIC X(10).
           05  GL-CODE             PIC X(2).
           05  GL-AMOUNT           PIC S9(7)V99.
           05  GL-VALUE-DATE       PIC 9(8).
           05  FILLER              PIC X(4).
