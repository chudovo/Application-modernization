#!/usr/bin/env bash
# Builds what a version needs and runs the contract against it.
#   ./run.sh before        INTQ.jcl under harness/jcl.py, the interest run is the COBOL program of case 30
#   ./run.sh first-port    the job translated step by step into a shell script, the interest run in Java
#   ./run.sh after         the pipeline, the interest run in Java
#   ./run.sh parallel      the old job and the pipeline on the 20 000 accounts of case 30, then a comparison
# cobc (GnuCOBOL 3), a JDK 21 with Maven and python3 must be on the PATH.
set -euo pipefail
cd "$(dirname "$0")"
here="$PWD"; case30="$here/../30-cobol-to-java"
export LC_ALL=C.UTF-8

cobol() {
    mkdir -p build
    cobc -x -std=ibm -fsign=EBCDIC -I "$case30/before/copy" -o build/intrun "$case30/before/INTRUN.cbl" 2> build/cobc.log \
        || { cat build/cobc.log; exit 1; }
    echo "$here/build/intrun"
}
java_program() {
    (cd "$case30/after" && mvn -q -B -DskipTests package > /dev/null)
    echo "java -jar $case30/after/target/intrun.jar"
}

version="${1:?usage: run.sh before|first-port|after|parallel}"
if [ "$version" = parallel ]; then
    old="$(cobol)"; new="$(java_program)"
    cd contract && INTQ_OLD="$old" INTQ_NEW="$new" python3 parallel.py
else
    if [ "$version" = before ]; then program="$(cobol)"; else program="$(java_program)"; fi
    cd contract && INTQ_VERSION="$version" INTQ_PROGRAM="$program" python3 test_contract.py -v
fi
