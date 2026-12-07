import { useState } from 'react';
import { OrderForm } from './OrderForm';
import { OrderList } from './OrderList';
import { useBusy, useSessionExpired } from './request';

export function App() {
  const [version, setVersion] = useState(0);
  const [message, setMessage] = useState('');
  const busy = useBusy();
  const sessionExpired = useSessionExpired();

  return (
    <>
      {busy && <div data-test="busy">Working…</div>}
      {sessionExpired && <div data-test="session-expired">Your session has expired. <a href="/login">Sign in again</a></div>}

      <h1>Order entry</h1>
      <OrderList version={version} onMessage={setMessage} />
      <p data-test="message">{message}</p>

      <h2>New order</h2>
      <OrderForm onMessage={setMessage} onSaved={() => setVersion((v) => v + 1)} />
    </>
  );
}
