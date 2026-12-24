#!/usr/bin/env bash
# INTQ, translated step by step from INTQ.jcl.
#   intq.sh <data directory> <last closing> <this closing> <quarter>
# The interest run is the command in INTQ_INTRUN.
DATA="$1"; LAST="$2"; THIS="$3"; QTR="$4"
cd "$DATA" || exit 16
MAXRC=0
ended() { [ "$1" -gt "$MAXRC" ] && MAXRC="$1"; echo "$2 RC=$1"; }

# STEP005  work file of an earlier attempt
rm -f BANK.INTQ.TXNSORT
ended 0 STEP005

# STEP010  SORT FIELDS=(1,10,CH,A,11,8,CH,A)
cat BANK.TXN.Q.BR001 BANK.TXN.Q.BR002 BANK.TXN.Q.ONLINE \
    | fold -b -w 40 | sort -k1.1,1.18 | tr -d '\n' > BANK.INTQ.TXNSORT
RC010=$?
ended $RC010 STEP010

# STEP020  COND=(0,NE,STEP010)
if [ $RC010 -eq 0 ]; then
    CUR=$(ls BANK.INTQ.MASTER.G* | sort | tail -1)                      # MASTER(0)
    NEW=$(printf 'BANK.INTQ.MASTER.G%04dV00' $(( 10#${CUR: -7:4} + 1 )))  # MASTER(+1)
    export DD_ACCTIN="$CUR" DD_TXNIN=BANK.INTQ.TXNSORT DD_ACCTOUT="$NEW"
    export DD_GLOUT="BANK.INTQ.GLPOST.$QTR" DD_REJOUT="BANK.INTQ.REJECT.$QTR" DD_PRTOUT="INTQ.STEP020.PRTOUT"
    echo "$LAST$THIS" | $INTQ_INTRUN > INTQ.STEP020.SYSOUT 2>&1
    RC020=$?
    ended $RC020 STEP020

    # STEP025  COND=(4,GE,STEP020): the run stopped, what it wrote is not a master
    if [ $RC020 -gt 4 ]; then
        rm -f "$NEW" "BANK.INTQ.GLPOST.$QTR" "BANK.INTQ.REJECT.$QTR"
        ended 0 STEP025
    fi
fi

# STEP030  COND=(4,LT): postings to the general ledger
if [ $MAXRC -lt 4 ]; then
    cp "BANK.INTQ.GLPOST.$QTR" BANK.GL.INPUT.INTQ
    ended $? STEP030
fi

# STEP040  COND=((4,LT),(4,NE,STEP020)): rejected transactions to the back office
if [ $MAXRC -le 4 ] && [ "$RC020" = 4 ]; then
    cp "BANK.INTQ.REJECT.$QTR" "BANK.BO.REJECTS.$QTR"
    ended $? STEP040
fi

# STEP050  COND=(4,LT): the master as it was before the run
if [ $MAXRC -lt 4 ]; then
    cp "$(ls BANK.INTQ.MASTER.G* | sort | tail -1)" "BANK.AUDIT.MASTER.$QTR"   # MASTER(0)
    ended $? STEP050
fi

# STEP090  COND=ONLY: there are no abends here. A failed run is reported by the scheduler.

echo "INTQ ENDED MAXRC=$MAXRC"
exit $MAXRC
