import { useEffect, useState } from 'react';
import { formatMoney } from './money';
import { request } from './request';
import type { Order } from './types';

export function OrderList({ version, onMessage }: { version: number; onMessage: (text: string) => void }) {
  const [orders, setOrders] = useState<Order[]>([]);
  const [search, setSearch] = useState('');
  const [reload, setReload] = useState(0);

  useEffect(() => {
    // orders.js aborted the previous search before it sent the next one. Without the cleanup, a slow answer
    // to "A" overwrites the answer to "Anj" that arrived before it.
    const previous = new AbortController();
    request('GET', `api/orders?q=${encodeURIComponent(search)}`, undefined, previous.signal).then(setOrders, () => {});
    return () => previous.abort();
  }, [search, version, reload]);

  async function remove(id: number) {
    if (!confirm(`Delete order ${id}?`)) return;
    try {
      await request('DELETE', `api/orders/${id}`);
      onMessage(`Order ${id} deleted`);
      setReload((n) => n + 1);
    } catch {
      // as before: a failed delete leaves the list as it is
    }
  }

  return (
    <>
      <p><label>Search by customer <input data-test="search" autoComplete="off" value={search} onChange={(e) => setSearch(e.target.value)} /></label></p>
      <table>
        <thead><tr><th>Customer</th><th>Total</th><th></th><th>Note</th><th></th></tr></thead>
        <tbody>
          {orders.map((order) => (
            <tr key={order.id} data-test="row">
              <td data-test="customer">{order.customer}</td>
              <td data-test="order-total">{formatMoney(order.total)}</td>
              <td data-test="order-express">{order.express ? 'express' : ''}</td>
              {/* React writes the note as text, which is what the old code did by hand. The line breaks it added
                  with <br> are kept by the style. */}
              <td data-test="order-note" style={{ whiteSpace: 'pre-line' }}>{order.note}</td>
              <td><button type="button" data-test="delete" onClick={() => remove(order.id)}>Delete</button></td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}
