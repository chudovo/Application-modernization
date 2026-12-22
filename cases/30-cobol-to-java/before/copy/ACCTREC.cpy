      *----------------------------------------------------------------
      * ACCTREC  ACCOUNT MASTER RECORD, 80 BYTES, FIXED
      *----------------------------------------------------------------
           05  ACCT-NO             PIC X(10).
           05  ACCT-BRANCH         PIC X(3).
           05  ACCT-NAME           PIC X(30).
           05  ACCT-PRODUCT        PIC X(3).
           05  ACCT-STATUS         PIC X.
               88  ACCT-IS-CLOSED      VALUE 'C'.
           05  ACCT-BALANCE        PIC S9(9)V99 COMP-3.
           05  ACCT-OPENED         PIC 9(8).
           05  ACCT-CLOSED         PIC 9(8).
           05  ACCT-INT-YTD        PIC S9(7)V99 COMP-3.
           05  ACCT-EXEMPT-LEFT    PIC 9(5)V99  COMP-3.
           05  FILLER              PIC X(2).
