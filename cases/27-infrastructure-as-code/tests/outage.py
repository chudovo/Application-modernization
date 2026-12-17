"""Asks for the list of orders ten times a second for the given number of seconds and reports
how long the site did not answer. scripts/adopt.sh runs it while Terraform takes the server over."""
import os
import sys
import time
import urllib.request

url = 'http://127.0.0.1:%s/orders' % os.environ.get('SHOP_PORT', '8080')
start, down_since, down_total, requests, failed = time.time(), None, 0.0, 0, 0
while time.time() - start < float(sys.argv[1]):
    now = time.time()
    try:
        ok = urllib.request.urlopen(url, timeout=2).status == 200
    except Exception:
        ok = False
    requests += 1
    if not ok:
        failed += 1
        down_since = down_since or now
    elif down_since:
        down_total += now - down_since
        down_since = None
    time.sleep(0.1)
if down_since:
    down_total += time.time() - down_since
print('RECORD outage: %d requests, %d failed, the site did not answer for %.1f seconds' % (requests, failed, down_total))
