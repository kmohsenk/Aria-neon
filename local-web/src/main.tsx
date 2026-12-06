import React, { useEffect, useState } from 'react';
import ReactDOM from 'react-dom/client';
import * as signalR from '@microsoft/signalr';

interface TableDto { id: number; number: string; name: string; status: string; activeOrderId?: number; }
interface KdsTicket { orderId: number; orderNumber: number; orderType: string; tableName?: string; createdAt: string; items: { orderItemId: number; itemName: string; quantity: number; kitchenStatus: string; note?: string; addons: string[] }[]; }

function App() {
  const path = window.location.pathname;
  const isKds = path.startsWith('/kds');
  const [token, setToken] = useState<string>(() => localStorage.getItem('aria_jwt') || '');
  const [pin, setPin] = useState('');
  const [pairCode, setPairCode] = useState(() => new URLSearchParams(window.location.search).get('code') || '');
  const [deviceToken, setDeviceToken] = useState<string>(() => localStorage.getItem('aria_device_token') || '');
  const [statusMsg, setStatusMsg] = useState('');
  const [tables, setTables] = useState<TableDto[]>([]);
  const [tickets, setTickets] = useState<KdsTicket[]>([]);

  const apiFetch = async <T,>(url: string, init?: RequestInit): Promise<T> => {
    const res = await fetch(url, {
      ...init,
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        ...(deviceToken ? { 'X-Aria-Device-Token': deviceToken } : {}),
        ...(init?.headers || {})
      }
    });
    if (!res.ok) throw new Error(`خطای سرور (${res.status})`);
    return res.status === 204 ? (undefined as T) : res.json();
  };

  const refreshData = async () => {
    if (!token) return;
    try {
      if (isKds) {
        setTickets(await apiFetch<KdsTicket[]>('/api/kds/tickets'));
      } else {
        setTables(await apiFetch<TableDto[]>('/api/tables'));
      }
    } catch (err) {
      setStatusMsg(err instanceof Error ? err.message : 'خطا در دریافت اطلاعات');
    }
  };

  useEffect(() => {
    if (!token) return;
    void refreshData();
    const conn = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/pos')
      .withAutomaticReconnect()
      .build();
    conn.on('TableStatusChanged', () => void refreshData());
    conn.on('KitchenTicketReceived', () => void refreshData());
    conn.on('KitchenItemStatusChanged', () => void refreshData());
    conn.on('OrderReadyForPickup', (p: { orderId: number }) => {
      setStatusMsg(`سفارش #${p.orderId} آماده تحویل است!`);
      void refreshData();
    });
    conn.start().then(() => conn.invoke('JoinGroup', isKds ? 'kds:all' : 'waiters')).catch(() => {});
    return () => { void conn.stop(); };
  }, [token, isKds]);

  const handlePair = async () => {
    try {
      const res = await apiFetch<{ deviceToken: string; deviceName: string }>('/api/devices/pair', {
        method: 'POST', body: JSON.stringify({ code: pairCode })
      });
      localStorage.setItem('aria_device_token', res.deviceToken);
      setDeviceToken(res.deviceToken);
      setStatusMsg(`دستگاه «${res.deviceName}» با موفقیت جفت شد.`);
    } catch (err) {
      setStatusMsg(err instanceof Error ? err.message : 'کد جفت‌سازی نامعتبر است');
    }
  };

  const handlePinLogin = async () => {
    try {
      const res = await apiFetch<{ accessToken: string }>('/api/auth/pin-login', {
        method: 'POST', body: JSON.stringify({ pin })
      });
      localStorage.setItem('aria_jwt', res.accessToken);
      setToken(res.accessToken);
      setStatusMsg('');
    } catch {
      setStatusMsg('پین وارد شده نادرست است.');
    }
  };

  const bumpTicket = async (orderId: number) => {
    await apiFetch(`/api/kds/orders/${orderId}/bump`, { method: 'POST' });
    await refreshData();
  };

  if (!token) {
    return (
      <div style={{ maxWidth: 400, margin: '48px auto', background: '#fff', padding: 24, borderRadius: 12, boxShadow: '0 2px 10px rgba(0,0,0,0.08)' }}>
        <h2 style={{ marginTop: 0 }}>{isKds ? 'نمایشگر آشپزخانه آریا (KDS)' : 'تبلت گارسون آریا'}</h2>
        {!deviceToken && (
          <div style={{ marginBottom: 16 }}>
            <label>کد ۶ رقمی جفت‌سازی دستگاه:</label>
            <input value={pairCode} onChange={e => setPairCode(e.target.value)} style={{ width: '100%', padding: 10, marginTop: 6 }} />
            <button onClick={handlePair} style={{ width: '100%', marginTop: 8, padding: 10, background: '#0f172a', color: '#fff', border: 0, borderRadius: 8 }}>جفت‌سازی دستگاه</button>
          </div>
        )}
        <label>ورود سریع با پین:</label>
        <input type="password" value={pin} onChange={e => setPin(e.target.value)} style={{ width: '100%', padding: 10, marginTop: 6 }} />
        <button onClick={handlePinLogin} style={{ width: '100%', marginTop: 10, padding: 12, background: '#2563eb', color: '#fff', border: 0, borderRadius: 8, fontWeight: 'bold' }}>ورود</button>
        {statusMsg && <p style={{ color: '#dc2626', marginTop: 12 }}>{statusMsg}</p>}
      </div>
    );
  }

  if (isKds) {
    return (
      <div style={{ minHeight: '100vh', background: '#0f172a', color: '#f8fafc', padding: 20 }}>
        <header style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 16 }}>
          <h2 style={{ margin: 0 }}>نمایشگر آشپزخانه آریا (KDS)</h2>
          <button onClick={() => void refreshData()} style={{ padding: '8px 16px', borderRadius: 8 }}>بروزرسانی</button>
        </header>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(280px, 1fr))', gap: 16 }}>
          {tickets.map(t => (
            <div key={t.orderId} style={{ background: '#1e293b', borderRadius: 12, padding: 16, border: '2px solid #334155' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', fontSize: 18 }}>
                <span>سفارش #{t.orderNumber}</span>
                <span>{t.tableName || t.orderType}</span>
              </div>
              <ul style={{ paddingRight: 18, margin: '12px 0' }}>
                {t.items.map(it => (
                  <li key={it.orderItemId} style={{ marginBottom: 6 }}>
                    <strong>{it.quantity}× {it.itemName}</strong>
                    {it.note && <div style={{ color: '#fbbf24', fontSize: 13 }}>یادداشت: {it.note}</div>}
                  </li>
                ))}
              </ul>
              <button onClick={() => void bumpTicket(t.orderId)} style={{ width: '100%', padding: 12, background: '#16a34a', color: '#fff', border: 0, borderRadius: 8, fontWeight: 'bold' }}>
                آماده شد (Bump)
              </button>
            </div>
          ))}
        </div>
      </div>
    );
  }

  return (
    <div style={{ padding: 16 }}>
      <header style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 16 }}>
        <h2 style={{ margin: 0 }}>سالن و میزها — گارسون آریا</h2>
        <button onClick={() => { localStorage.removeItem('aria_jwt'); setToken(''); }}>خروج</button>
      </header>
      {statusMsg && <div style={{ background: '#dcfce7', padding: 10, borderRadius: 8, marginBottom: 12 }}>{statusMsg}</div>}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(140px, 1fr))', gap: 12 }}>
        {tables.map(t => (
          <div key={t.id} style={{
            padding: 16, borderRadius: 12, textAlign: 'center', fontWeight: 'bold',
            background: t.status === 'Occupied' ? '#fee2e2' : '#dcfce7',
            border: `2px solid ${t.status === 'Occupied' ? '#ef4444' : '#22c55e'}`
          }}>
            <div>{t.name}</div>
            <div style={{ fontSize: 12, marginTop: 6 }}>{t.status === 'Occupied' ? 'اشغال' : 'آزاد'}</div>
          </div>
        ))}
      </div>
    </div>
  );
}

ReactDOM.createRoot(document.getElementById('root')!).render(<React.StrictMode><App /></React.StrictMode>);
