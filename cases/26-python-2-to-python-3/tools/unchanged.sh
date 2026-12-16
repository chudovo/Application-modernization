#!/bin/sh
# For the record: the old files on Python 3 without a change, and the output of 2to3 without the fixes by hand.
cd "$(dirname "$0")/.."
echo "--- python run.py with the old files on Python 3"
docker run --rm -v "$PWD/before:/app:ro" -w /app -e PYTHONDONTWRITEBYTECODE=1 python:3.15-slim python run.py
echo "RESULT old files on Python 3: exit code $?"
failed=0; total=0
for f in $(cd before && find . -name '*.py' | sort); do
  total=$((total + 1))
  docker run --rm -v "$PWD/before:/app:ro" -w /app python:3.15-slim python -c "import ast,sys; ast.parse(open(sys.argv[1], encoding='utf-8').read())" "$f" 2>/dev/null || failed=$((failed + 1))
done
echo "RESULT old files on Python 3: $failed of $total files are not valid Python 3"

echo "--- the output of 2to3, nothing else"
tools/2to3.sh .2to3
docker rm -f stockroom-2to3 >/dev/null 2>&1
docker run -d --name stockroom-2to3 -v "$PWD/.2to3:/app:ro" -v "$PWD/.data/seed:/seed:ro" -w /app -p 8104:8000 \
  -e PYTHONDONTWRITEBYTECODE=1 -e STOCKROOM_DATA=/seed python:3.15-slim python run.py >/dev/null
for i in 1 2 3 4 5 6 7 8 9 10; do curl -s -o /dev/null http://localhost:8104/health && break; sleep 1; done
answers=""
for path in /health /items /customers /export/stock.csv; do
  answers="$answers $(curl -s -o /dev/null -w '%{http_code}' http://localhost:8104$path)"
done
echo "RESULT output of 2to3 alone, status of /health /items /customers /export/stock.csv:$answers"
docker logs stockroom-2to3 2>&1 | grep -E '^[A-Za-z]+Error' | sort | uniq -c
docker rm -f stockroom-2to3 >/dev/null 2>&1
rm -rf .2to3
