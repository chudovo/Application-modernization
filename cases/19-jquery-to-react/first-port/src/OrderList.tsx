import { useEffect, useState } from 'react';
import { request } from './request';
import type { Order } from './types';

const money = new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR' });

export function OrderList({ version, onMessage }: { version: number; onMessage: (text: string) => void }) {
  const [orders, setOrders] = useState<Order[]>([]);
  const [search, setSearch] = useState('');
  const [reload, setReload] = useState(0);

  useEffect(() => {
    request('GET', `api/orders?q=${encodeURIComponent(search)}`).then(setOrders);
  }, [search, version, reload]);

  async function remove(id: number) {
    if (!confirm(`Delete order ${id}?`)) return;
    try {
      await request('DELETE', `api/orders/${id}`);
      onMessage(`Order ${id} deleted`);
      setReload((n) => n + 1);
    } catch {
      onMessage('Something went wrong');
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
              <td data-test="order-total">{money.format(order.total)}</td>
              <td data-test="order-express">{order.express ? 'express' : ''}</td>
              <td data-test="order-note">{order.note}</td>
              <td><button type="button" data-test="delete" onClick={() => remove(order.id)}>Delete</button></td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}
