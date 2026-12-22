#!/usr/bin/env bash
# Builds one version of the interest run and checks it.
#   ./run.sh before|first-port|after              the contract, files as GnuCOBOL on Linux reads them
#   ./run.sh after ebcdic                         the contract, files as they lie on the host (Java only)
#   ./run.sh first-port|after parallel [clean]    the COBOL program and a Java version on the same 20 000
#                                                 accounts, then a comparison of everything they wrote
#   ./run.sh before parallel                      the COBOL program against itself, compiled with the
#                                                 arithmetic of the older host compilers
# cobc (GnuCOBOL 3), a JDK 21 with Maven and python3 must be on the PATH.
set -euo pipefail
cd "$(dirname "$0")"
here="$PWD"

version="${1:?usage: run.sh before|first-port|after [contract|ebcdic|parallel [clean]]}"
mode="${2:-contract}"

build() {
    if [ "$1" = before ]; then
        mkdir -p before/build
        # -std=ibm: the dialect of the host compiler. -fsign=EBCDIC: signed zoned numbers carry the sign
        # as on the host. The collating sequence of the host is named in the program itself.
        cobc -x -std=ibm -fsign=EBCDIC -I before/copy -o before/build/intrun before/INTRUN.cbl 2> before/build/cobc.log \
            || { cat before/build/cobc.log; exit 1; }
        echo "$here/before/build/intrun"
    else
        (cd "$1" && mvn -q -B -DskipTests package > /dev/null)
        echo "java -jar $here/$1/target/intrun.jar"
    fi
}

# Runs a command on the two input files in a directory and leaves its files, console output and exit code there.
run_in() {
    local dir="$1"; shift
    for dd in ACCTIN TXNIN ACCTOUT GLOUT REJOUT PRTOUT; do export "DD_$dd=$dir/$dd"; done
    local code=0
    echo 2026063020260930 | "$@" > "$dir/SYSOUT" 2>&1 || code=$?
    echo "$code" > "$dir/RC"
}

if [ "$mode" = parallel ]; then
    old="$(build before)"; new="$(build "$version")"
    cobc -Wall -fsyntax-only -std=ibm -I before/copy before/INTRUN.cbl 2>&1 | grep "warning: precision" || true
    work="$here/contract/work"; rm -rf "$work"; mkdir -p "$work/old" "$work/new"
    echo "== input: $(cd contract && python3 volume.py "$work/old" ${3:-})"
    cp "$work/old/ACCTIN" "$work/old/TXNIN" "$work/new/"
    if [ "$version" = before ]; then
        # The same COBOL source with the arithmetic of the older host compilers, see the README.
        cobc -x -std=ibm -fsign=EBCDIC -farithmetic-osvs -I before/copy -o before/build/intrun-osvs before/INTRUN.cbl 2> /dev/null
        new="$here/before/build/intrun-osvs"
    fi
    run_in "$work/old" $old
    run_in "$work/new" $new
    echo "== console output of $version"; grep -v "Picked up" "$work/new/SYSOUT" | head -4 || true
    echo "== comparison"
    cat "$work/old/PRTOUT"
    cd contract && python3 compare.py "$work/old" "$work/new"
else
    [ "$mode" = ebcdic ] && export INTRUN_ENCODING=ebcdic
    echo "== $version: $(cobc --version | head -1), $(java -version 2>&1 | grep -i version | head -1)"
    INTRUN="$(build "$version")"; export INTRUN
    cd contract && python3 test_contract.py -v
fi
