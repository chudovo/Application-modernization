import { useState } from 'react';
import { OrderForm } from './OrderForm';
import { OrderList } from './OrderList';

// The first port: orders.js translated the way the screen looks. site.js was not on anybody's list.
export function App() {
  const [version, setVersion] = useState(0);
  const [message, setMessage] = useState('');

  return (
    <>
      <h1>Order entry</h1>
      <OrderList version={version} onMessage={setMessage} />
      <p data-test="message">{message}</p>
      <h2>New order</h2>
      <OrderForm onMessage={setMessage} onSaved={() => setVersion((v) => v + 1)} />
    </>
  );
}
