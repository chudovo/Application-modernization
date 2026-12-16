# Prints what this interpreter computes, one result per line, in a fixed order.
# Part 1: the discount in cents for every net amount up to 100.00 and every percentage up to 50.
# Part 2: the text of a stock value for up to 300 pieces at every price up to 20.00.
# Runs on Python 2.7 and on Python 3 without a change.
import sys

out = []
for net in range(1, 10001):
    for percent in range(1, 51):
        out.append('%d' % int(round(net * percent / 100.0)))
out.append('--')
for price_cents in range(1, 2001):
    price = price_cents / 100.0
    for stock in range(0, 301):
        out.append('%s' % (stock * price))
sys.stdout.write('\n'.join(out) + '\n')
