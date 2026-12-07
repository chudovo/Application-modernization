import { useState } from 'react';
import { request } from './request';
import type { Line } from './types';

const money = new Intl.NumberFormat('de-DE', { style: 'currency', currency: 'EUR' });
const emptyLine = (): Line => ({ sku: '', qty: '', price: '' });
const amount = (line: Line) => (parseFloat(line.qty) || 0) * (parseFloat(line.price) || 0);

export function OrderForm({ onMessage, onSaved }: { onMessage: (text: string) => void; onSaved: () => void }) {
  const [customer, setCustomer] = useState('');
  const [express, setExpress] = useState(false);
  const [note, setNote] = useState('');
  const [lines, setLines] = useState<Line[]>([emptyLine()]);
  const [errors, setErrors] = useState<Record<string, string>>({});

  const change = (index: number, field: keyof Line, value: string) =>
    setLines(lines.map((line, i) => (i === index ? { ...line, [field]: value } : line)));

  async function save() {
    setErrors({});
    onMessage('');
    try {
      const result = await request('POST', 'api/orders', {
        customer,
        express,
        note,
        lines: lines.map((line) => ({ sku: line.sku, qty: parseFloat(line.qty) || 0, price: parseFloat(line.price) || 0 })),
      });
      if (result.errors) {
        setErrors(result.errors);
        return;
      }
      setCustomer('');
      setExpress(false);
      setNote('');
      setLines([emptyLine()]);
      onMessage('Saved');
      onSaved();
    } catch {
      onMessage('Something went wrong');
    }
  }

  return (
    <div>
      <p>
        <label>Customer <input data-test="customer-name" autoComplete="off" value={customer} onChange={(e) => setCustomer(e.target.value)} /></label>{' '}
        <span className="error" data-test="error-customer">{errors.customer}</span>
      </p>
      <p><label><input type="checkbox" data-test="express" checked={express} onChange={(e) => setExpress(e.target.checked)} /> Express delivery</label></p>
      <p><label>Note <textarea data-test="note" rows={2} value={note} onChange={(e) => setNote(e.target.value)} /></label></p>
      <table>
        <thead><tr><th>Article</th><th>Quantity</th><th>Price</th><th>Amount</th><th></th></tr></thead>
        <tbody>
          {lines.map((line, index) => (
            <tr key={index} data-test="line">
              <td><input data-test="sku" size={10} value={line.sku} onChange={(e) => change(index, 'sku', e.target.value)} /></td>
              <td><input data-test="qty" size={6} value={line.qty} onChange={(e) => change(index, 'qty', e.target.value)} /></td>
              <td><input data-test="price" size={8} value={line.price} onChange={(e) => change(index, 'price', e.target.value)} /></td>
              <td data-test="line-total">{money.format(amount(line))}</td>
              <td><button type="button" data-test="remove-line" onClick={() => setLines(lines.filter((_, i) => i !== index))}>Remove</button></td>
            </tr>
          ))}
        </tbody>
      </table>
      <p>
        <button type="button" data-test="add-line" onClick={() => setLines([...lines, emptyLine()])}>Add line</button>{' '}
        <span className="error" data-test="error-lines">{errors.lines}</span>
      </p>
      <p>Total: <strong data-test="total">{money.format(lines.reduce((sum, line) => sum + amount(line), 0))}</strong></p>
      <button type="button" data-test="save" onClick={save}>Save</button>
    </div>
  );
}
