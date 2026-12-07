import { useEffect, useRef, useState, type FormEvent } from 'react';
import { formatMoney, parseNumber } from './money';
import { request, RequestError } from './request';
import type { Line } from './types';

let nextKey = 1;
const emptyLine = (): Line & { key: number } => ({ key: nextKey++, sku: '', qty: '', price: '' });
const amount = (line: Line) => parseNumber(line.qty) * parseNumber(line.price);

export function OrderForm({ onMessage, onSaved }: { onMessage: (text: string) => void; onSaved: () => void }) {
  const [customer, setCustomer] = useState('');
  const [express, setExpress] = useState(false);
  const [note, setNote] = useState('');
  const [lines, setLines] = useState([emptyLine()]);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [saving, setSaving] = useState(false);
  const sending = useRef(false);
  const added = useRef<HTMLInputElement>(null);
  const [focusKey, setFocusKey] = useState(0);

  // orders.js: addLine().find('.sku').focus(). People who enter orders all day type on without the mouse.
  useEffect(() => { if (focusKey) added.current?.focus(); }, [focusKey]);

  const change = (key: number, field: keyof Line, value: string) =>
    setLines(lines.map((line) => (line.key === key ? { ...line, [field]: value } : line)));

  function addLine() {
    const line = emptyLine();
    setLines([...lines, line]);
    setFocusKey(line.key);
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    if (sending.current) return;   // the second click of a double click
    sending.current = true;
    setSaving(true);
    setErrors({});
    onMessage('');
    try {
      await request('POST', 'api/orders', {
        customer,
        express: express ? 1 : 0,   // the backend compares with '1'; String(true) is 'true'
        note,
        lines: lines.map((line) => ({ sku: line.sku, qty: parseNumber(line.qty), price: parseNumber(line.price) })),
      });
      setCustomer('');
      setExpress(false);
      setNote('');
      setLines([emptyLine()]);
      onMessage('Saved');
      onSaved();
    } catch (error) {
      if (error instanceof RequestError && error.status === 422) setErrors(error.body.errors);
    } finally {
      sending.current = false;
      setSaving(false);
    }
  }

  return (
    // A real form with a submit button: Enter in a field saves, as it did.
    <form onSubmit={save}>
      <p>
        <label>Customer <input data-test="customer-name" autoComplete="off" value={customer} onChange={(e) => setCustomer(e.target.value)} /></label>{' '}
        <span className="error" data-test="error-customer">{errors.customer}</span>
      </p>
      <p><label><input type="checkbox" data-test="express" checked={express} onChange={(e) => setExpress(e.target.checked)} /> Express delivery</label></p>
      <p><label>Note <textarea data-test="note" rows={2} value={note} onChange={(e) => setNote(e.target.value)} /></label></p>
      <table>
        <thead><tr><th>Article</th><th>Quantity</th><th>Price</th><th>Amount</th><th></th></tr></thead>
        <tbody>
          {lines.map((line) => (
            <tr key={line.key} data-test="line">
              <td><input data-test="sku" size={10} ref={line.key === focusKey ? added : undefined} value={line.sku} onChange={(e) => change(line.key, 'sku', e.target.value)} /></td>
              <td><input data-test="qty" size={6} value={line.qty} onChange={(e) => change(line.key, 'qty', e.target.value)} /></td>
              <td><input data-test="price" size={8} value={line.price} onChange={(e) => change(line.key, 'price', e.target.value)} /></td>
              <td data-test="line-total">{formatMoney(amount(line))}</td>
              <td><button type="button" data-test="remove-line" onClick={() => setLines(lines.filter((other) => other.key !== line.key))}>Remove</button></td>
            </tr>
          ))}
        </tbody>
      </table>
      <p>
        <button type="button" data-test="add-line" onClick={addLine}>Add line</button>{' '}
        <span className="error" data-test="error-lines">{errors.lines}</span>
      </p>
      <p>Total: <strong data-test="total">{formatMoney(lines.reduce((sum, line) => sum + amount(line), 0))}</strong></p>
      <button type="submit" data-test="save" disabled={saving}>Save</button>
    </form>
  );
}
