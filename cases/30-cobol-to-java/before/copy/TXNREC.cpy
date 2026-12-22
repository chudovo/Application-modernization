      *----------------------------------------------------------------
      * TXNREC   TRANSACTION RECORD, 40 BYTES, FIXED
      *          SORTED BY ACCOUNT NUMBER AND VALUE DATE (STEP SORT01)
      *----------------------------------------------------------------
           05  TXN-ACCT-NO         PIC X(10).
           05  TXN-VALUE-DATE      PIC 9(8).
           05  TXN-AMOUNT          PIC S9(7)V99.
           05  TXN-CODE            PIC X(2).
           05  TXN-TEXT            PIC X(11).
