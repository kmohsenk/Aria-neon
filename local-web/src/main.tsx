import React, { useEffect, useMemo, useState } from 'react';
import ReactDOM from 'react-dom/client';
import * as signalR from '@microsoft/signalr';

interface SectionDto { id: number; name: string; }
interface TableDto { id: number; sectionId: number; number: string; name: string; status: string; activeOrderId?: number; billRequested?: boolean; }
interface CategoryDto { id: number; name: string; }
interface MenuItemDto { id: number; categoryId: number; name: string; basePrice: number; isAvailable: boolean; addonGroupIds: number[]; }
interface AddonGroupDto { id: number; name: string; isRequired: boolean; maxSelect: number; addons: { id: number; name: string; priceDelta: number; isAvailable: boolean }[]; }
interface OrderItemDto { id: number; itemName: string; quantity: number; lineTotal: number; kitchenStatus: string; note?: string; addons: { name: string }[]; }
interface OrderDto { id: number; orderNumber: number; totalAmount: number; status: string; items: OrderItemDto[]; }
interface KdsTicket { orderId: number; orderNumber: number; orderType: string; tableName?: string; createdAt: string; items: { orderItemId: number; itemName: string; quantity: number; kitchenStatus: string; note?: string; addons: string[] }[]; }

const fmtToman = (rial: number) => `${Math.round(rial / 10).toLocaleString('fa-IR')} تومان`;

function App() {
  const isKds = window.location.pathname.startsWith('/kds');
  const [token, setToken] = useState(() => localStorage.getItem('aria_jwt') || '');
  const [deviceToken, setDeviceToken] = useState(() => localStorage.getItem('aria_device_token') || '');
  const [pairCode, setPairCode] = useState(() => new URLSearchParams(window.location.search).get('code') || '');
  const [pin, setPin] = useState('');
  const [toast, setToast] = useState('');

  const [sections, setSections] = useState<SectionDto[]>([]);
  const [activeSectionId, setActiveSectionId] = useState<number | null>(null);
  const [tables, setTables] = useState<TableDto[]>([]);
  const [selectedTable, setSelectedTable] = useState<TableDto | null>(null);
  const [activeOrder, setActiveOrder] = useState<OrderDto | null>(null);
  const [categories, setCategories] = useState<CategoryDto[]>([]);
  const [activeCatId, setActiveCatId] = useState<number | null>(null);
  const [menuItems, setMenuItems] = useState<MenuItemDto[]>([]);
  const [addonGroups, setAddonGroups] = useState<AddonGroupDto[]>([]);
  const [search, setSearch] = useState('');
  const [addonModalItem, setAddonModalItem] = useState<MenuItemDto | null>(null);
  const [selectedAddonIds, setSelectedAddonIds] = useState<number[]>([]);
  const [itemNote, setItemNote] = useState('');

  const [tickets, setTickets] = useState<KdsTicket[]>([]);
  const [recalledTickets, setRecalledTickets] = useState<KdsTicket[]>([]);
  const [showRecall, setShowRecall] = useState(false);
  const [nowTick, setNowTick] = useState(() => Date.now());

  const apiFetch = async <T,>(url: string, init?: RequestInit): Promise<T> => {
    const res = await fetch(url, {
      ...init,
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        ...(deviceToken ? { 'X-Aria-Device-Token': deviceToken } : {}),
        ...(init?.headers || {}),
      },
    });
    if (!res.ok) {
      let msg = `خطای سرور (${res.status})`;
      try { const e = await res.json(); if (e?.message) msg = e.message; } catch {}
      throw new Error(msg);
    }
    return res.status === 204 ? (undefined as T) : res.json();
  };

  const notify = (m: string) => { setToast(m); setTimeout(() => setToast(''), 4000); };

  const loadWaiterData = async () => {
    const [sec, tbl, cats, items, ags] = await Promise.all([
      apiFetch<SectionDto[]>('/api/tables/sections'),
      apiFetch<TableDto[]>('/api/tables'),
      apiFetch<CategoryDto[]>('/api/menu/categories?activeNow=true'),
      apiFetch<MenuItemDto[]>('/api/menu/items?activeNow=true'),
      apiFetch<AddonGroupDto[]>('/api/menu/addon-groups'),
    ]);
    setSections(sec);
    if (sec.length && activeSectionId === null) setActiveSectionId(sec[0].id);
    setTables(tbl);
    setCategories(cats);
    if (cats.length && activeCatId === null) setActiveCatId(cats[0].id);
    setMenuItems(items);
    setAddonGroups(ags);
  };

  const loadKdsData = async () => setTickets(await apiFetch<KdsTicket[]>('/api/kds/tickets'));

  useEffect(() => {
    if (!token) return;
    void (isKds ? loadKdsData() : loadWaiterData());

    const conn = new signalR.HubConnectionBuilder().withUrl('/hubs/pos').withAutomaticReconnect().build();
    conn.on('TableStatusChanged', () => !isKds && void loadWaiterData());
    conn.on('KitchenTicketReceived', () => isKds && void loadKdsData());
    conn.on('KitchenItemStatusChanged', () => void (isKds ? loadKdsData() : loadWaiterData()));
    conn.on('OrderReadyForPickup', (p: { orderId: number }) => {
      notify(`سفارش #${p.orderId} آماده تحویل است!`);
      void (isKds ? loadKdsData() : loadWaiterData());
    });
    conn.start().then(() => conn.invoke('JoinGroup', isKds ? 'kds:all' : 'waiters')).catch(() => {});

    const timer = isKds ? setInterval(() => setNowTick(Date.now()), 15000) : undefined;
    return () => { void conn.stop(); if (timer) clearInterval(timer); };
  }, [token, isKds]);

  const openTable = async (table: TableDto) => {
    setSelectedTable(table);
    try {
      if (table.activeOrderId) {
        setActiveOrder(await apiFetch<OrderDto>(`/api/orders/${table.activeOrderId}`));
      } else {
        const created = await apiFetch<OrderDto>('/api/orders', {
          method: 'POST', body: JSON.stringify({ orderType: 'DineIn', tableId: table.id }),
        });
        setActiveOrder(created);
        await loadWaiterData();
      }
    } catch (e) {
      notify(e instanceof Error ? e.message : 'خطا در باز کردن میز');
    }
  };

  const commitAddItem = async (item: MenuItemDto, addonIds: number[], note: string) => {
    if (!activeOrder) return;
    try {
      const updated = await apiFetch<OrderDto>(`/api/orders/${activeOrder.id}/items`, {
        method: 'POST', body: JSON.stringify({ menuItemId: item.id, quantity: 1, addonIds, note: note || null }),
      });
      setActiveOrder(updated);
      setAddonModalItem(null);
      setSelectedAddonIds([]);
      setItemNote('');
    } catch (e) {
      notify(e instanceof Error ? e.message : 'خطا در افزودن آیتم');
    }
  };

  const onMenuItemTap = (item: MenuItemDto) => {
    if (!item.isAvailable) return;
    if (item.addonGroupIds.length > 0) {
      setAddonModalItem(item);
      setSelectedAddonIds([]);
      setItemNote('');
    } else {
      void commitAddItem(item, [], '');
    }
  };

  const sendToKitchen = async () => {
    if (!activeOrder) return;
    try {
      const res = await apiFetch<{ dispatchedItems: unknown[] }>(`/api/orders/${activeOrder.id}/send-to-kitchen`, { method: 'POST' });
      notify(res.dispatchedItems.length > 0 ? `${res.dispatchedItems.length} قلم جدید به آشپزخانه ارسال شد.` : 'آیتم جدیدی برای ارسال وجود ندارد.');
      setActiveOrder(await apiFetch<OrderDto>(`/api/orders/${activeOrder.id}`));
    } catch (e) {
      notify(e instanceof Error ? e.message : 'خطا در ارسال به آشپزخانه');
    }
  };

  const toggleKdsItem = async (itemId: number, currentStatus: string) => {
    const next = currentStatus === 'Sent' ? 'Preparing' : 'Ready';
    await apiFetch(`/api/kds/items/${itemId}/status`, { method: 'PATCH', body: JSON.stringify({ kitchenStatus: next }) });
    await loadKdsData();
  };

  const bumpOrder = async (ticket: KdsTicket) => {
    await apiFetch(`/api/kds/orders/${ticket.orderId}/bump`, { method: 'POST' });
    setRecalledTickets(prev => [ticket, ...prev].slice(0, 10));
    await loadKdsData();
  };

  const filteredItems = useMemo(() => menuItems.filter(m =>
    (activeCatId === null || m.categoryId === activeCatId) &&
    (!search.trim() || m.name.includes(search.trim()))
  ), [menuItems, activeCatId, search]);

  if (!token) {
    return (
      <div style={{ maxWidth: 400, margin: '48px auto', background: '#fff', padding: 24, borderRadius: 14, boxShadow: '0 4px 16px rgba(0,0,0,0.08)' }}>
        <h2 style={{ marginTop: 0 }}>{isKds ? 'نمایشگر آشپزخانه آریا (KDS)' : 'تبلت گارسون آریا'}</h2>
        {!deviceToken && (
          <div style={{ marginBottom: 16 }}>
            <label>کد ۶ رقمی جفت‌سازی:</label>
            <input value={pairCode} onChange={e => setPairCode(e.target.value)} style={{ width: '100%', padding: 10, marginTop: 6 }} />
            <button onClick={async () => {
              try {
                const r = await apiFetch<{ deviceToken: string; deviceName: string }>('/api/devices/pair', { method: 'POST', body: JSON.stringify({ code: pairCode }) });
                localStorage.setItem('aria_device_token', r.deviceToken);
                setDeviceToken(r.deviceToken);
                notify(`دستگاه «${r.deviceName}» جفت شد.`);
              } catch (e) { notify(e instanceof Error ? e.message : 'خطا'); }
            }} style={{ width: '100%', marginTop: 8, padding: 10, background: '#0f172a', color: '#fff', border: 0, borderRadius: 8 }}>جفت‌سازی</button>
          </div>
        )}
        <label>پین ورود (۴ تا ۶ رقم):</label>
        <input type="password" value={pin} onChange={e => setPin(e.target.value)} style={{ width: '100%', padding: 10, marginTop: 6 }} />
        <button onClick={async () => {
          try {
            const r = await apiFetch<{ accessToken: string }>('/api/auth/pin-login', { method: 'POST', body: JSON.stringify({ pin }) });
            localStorage.setItem('aria_jwt', r.accessToken);
            setToken(r.accessToken);
          } catch { notify('پین نادرست است.'); }
        }} style={{ width: '100%', marginTop: 10, padding: 12, background: '#2563eb', color: '#fff', border: 0, borderRadius: 8, fontWeight: 'bold' }}>ورود</button>
        {toast && <p style={{ color: '#dc2626', marginTop: 12 }}>{toast}</p>}
      </div>
    );
  }

  if (isKds) {
    return (
      <div style={{ minHeight: '100vh', background: '#0f172a', color: '#f8fafc', padding: 18 }}>
        <header style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16 }}>
          <h2 style={{ margin: 0 }}>نمایشگر آشپزخانه آریا (KDS)</h2>
          <div style={{ display: 'flex', gap: 8 }}>
            <button onClick={() => setShowRecall(s => !s)} style={{ padding: '8px 14px', borderRadius: 8, background: '#334155', color: '#fff', border: 0 }}>
              بازخوانی ({recalledTickets.length})
            </button>
            <button onClick={() => void loadKdsData()} style={{ padding: '8px 14px', borderRadius: 8, border: 0 }}>بروزرسانی</button>
          </div>
        </header>
        {showRecall && recalledTickets.length > 0 && (
          <div style={{ background: '#1e293b', padding: 12, borderRadius: 10, marginBottom: 16 }}>
            <strong>۱۰ سفارش آخر تکمیل‌شده:</strong>
            <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginTop: 8 }}>
              {recalledTickets.map(r => (
                <span key={r.orderId} style={{ background: '#334155', padding: '6px 10px', borderRadius: 6 }}>
                  سفارش #{r.orderNumber} ({r.tableName || r.orderType})
                </span>
              ))}
            </div>
          </div>
        )}
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(290px, 1fr))', gap: 16 }}>
          {tickets.map(t => {
            const mins = Math.max(0, Math.floor((nowTick - new Date(t.createdAt).getTime()) / 60000));
            const borderColor = mins >= 20 ? '#ef4444' : mins >= 10 ? '#f59e0b' : '#22c55e';
            return (
              <div key={t.orderId} style={{ background: '#1e293b', borderRadius: 12, padding: 16, border: `3px solid ${borderColor}` }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', fontSize: 18 }}>
                  <span>سفارش #{t.orderNumber}</span>
                  <span>{t.tableName || t.orderType} — {mins} دقیقه</span>
                </div>
                <div style={{ margin: '12px 0', display: 'grid', gap: 8 }}>
                  {t.items.map(it => (
                    <div key={it.orderItemId} onClick={() => void toggleKdsItem(it.orderItemId, it.kitchenStatus)}
                      style={{ padding: 10, borderRadius: 8, cursor: 'pointer', background: it.kitchenStatus === 'Preparing' ? '#854d0e' : '#334155' }}>
                      <strong>{it.quantity}× {it.itemName}</strong>
                      {it.addons.length > 0 && <div style={{ fontSize: 12, opacity: 0.85 }}>{it.addons.join('، ')}</div>}
                      {it.note && <div style={{ color: '#fde047', fontSize: 13 }}>یادداشت: {it.note}</div>}
                    </div>
                  ))}
                </div>
                <button onClick={() => void bumpOrder(t)} style={{ width: '100%', padding: 12, background: '#16a34a', color: '#fff', border: 0, borderRadius: 8, fontWeight: 'bold' }}>
                  آماده شد (Bump)
                </button>
              </div>
            );
          })}
        </div>
      </div>
    );
  }

  if (selectedTable && activeOrder) {
    return (
      <div style={{ padding: 14, maxWidth: 900, margin: '0 auto' }}>
        <header style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 12 }}>
          <button onClick={() => { setSelectedTable(null); setActiveOrder(null); }} style={{ padding: '8px 14px', borderRadius: 8 }}>← بازگشت به میزها</button>
          <strong>{selectedTable.name} — سفارش #{activeOrder.orderNumber}</strong>
          <strong>{fmtToman(activeOrder.totalAmount)}</strong>
        </header>
        {toast && <div style={{ background: '#dcfce7', padding: 10, borderRadius: 8, marginBottom: 10 }}>{toast}</div>}
        <input placeholder="جستجو در منو..." value={search} onChange={e => setSearch(e.target.value)} style={{ width: '100%', padding: 10, borderRadius: 8, border: '1px solid #cbd5e1', marginBottom: 10 }} />
        <div style={{ display: 'flex', gap: 8, overflowX: 'auto', marginBottom: 12 }}>
          {categories.map(c => (
            <button key={c.id} onClick={() => setActiveCatId(c.id)} style={{
              padding: '8px 14px', borderRadius: 20, border: 0, whiteSpace: 'nowrap',
              background: activeCatId === c.id ? '#0f172a' : '#e2e8f0', color: activeCatId === c.id ? '#fff' : '#0f172a',
            }}>{c.name}</button>
          ))}
        </div>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(150px, 1fr))', gap: 10, marginBottom: 16 }}>
          {filteredItems.map(item => (
            <button key={item.id} disabled={!item.isAvailable} onClick={() => onMenuItemTap(item)} style={{
              padding: 12, borderRadius: 10, border: '1px solid #cbd5e1', background: item.isAvailable ? '#fff' : '#f1f5f9', textAlign: 'right',
            }}>
              <div style={{ fontWeight: 'bold' }}>{item.name}</div>
              <div style={{ fontSize: 12, color: '#475569', marginTop: 4 }}>{fmtToman(item.basePrice)}</div>
            </button>
          ))}
        </div>
        <div style={{ background: '#fff', padding: 14, borderRadius: 12, border: '1px solid #e2e8f0' }}>
          <h4 style={{ margin: '0 0 10px' }}>اقلام سفارش ({activeOrder.items.length})</h4>
          {activeOrder.items.map(it => (
            <div key={it.id} style={{ display: 'flex', justifyContent: 'space-between', padding: '6px 0', borderBottom: '1px solid #f1f5f9' }}>
              <span>{it.quantity}× {it.itemName} <small style={{ color: it.kitchenStatus === 'Pending' ? '#d97706' : '#16a34a' }}>({it.kitchenStatus === 'Pending' ? 'ارسال‌نشده' : 'ارسال‌شده'})</small></span>
              <span>{fmtToman(it.lineTotal)}</span>
            </div>
          ))}
          <div style={{ display: 'flex', gap: 10, marginTop: 12 }}>
            <button onClick={() => void sendToKitchen()} style={{ flex: 1, padding: 12, background: '#16a34a', color: '#fff', border: 0, borderRadius: 10, fontWeight: 'bold' }}>
              ارسال اقلام جدید به آشپزخانه
            </button>
          </div>
        </div>
        {addonModalItem && (
          <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.5)', display: 'flex', alignItems: 'center', justifyContent: 'center', padding: 16 }}>
            <div style={{ background: '#fff', borderRadius: 14, padding: 20, width: '100%', maxWidth: 420 }}>
              <h3 style={{ marginTop: 0 }}>{addonModalItem.name}</h3>
              {addonGroups.filter(g => addonModalItem.addonGroupIds.includes(g.id)).map(g => (
                <div key={g.id} style={{ marginBottom: 12 }}>
                  <strong>{g.name} {g.isRequired ? '(اجباری)' : ''}</strong>
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginTop: 6 }}>
                    {g.addons.map(a => (
                      <label key={a.id} style={{ padding: '6px 10px', border: '1px solid #cbd5e1', borderRadius: 8 }}>
                        <input type="checkbox" checked={selectedAddonIds.includes(a.id)}
                          onChange={e => setSelectedAddonIds(prev => e.target.checked ? [...prev, a.id] : prev.filter(x => x !== a.id))} /> {a.name} (+{fmtToman(a.priceDelta)})
                      </label>
                    ))}
                  </div>
                </div>
              ))}
              <input placeholder="یادداشت آشپزخانه (مثلاً بدون پیاز)" value={itemNote} onChange={e => setItemNote(e.target.value)} style={{ width: '100%', padding: 10, marginBottom: 12 }} />
              <div style={{ display: 'flex', gap: 8 }}>
                <button onClick={() => setAddonModalItem(null)} style={{ flex: 1, padding: 10 }}>انصراف</button>
                <button onClick={() => void commitAddItem(addonModalItem, selectedAddonIds, itemNote)} style={{ flex: 1, padding: 10, background: '#2563eb', color: '#fff', border: 0, borderRadius: 8 }}>افزودن</button>
              </div>
            </div>
          </div>
        )}
      </div>
    );
  }

  return (
    <div style={{ padding: 16 }}>
      <header style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 14 }}>
        <h2 style={{ margin: 0 }}>سالن و میزها — گارسون آریا</h2>
        <button onClick={() => { localStorage.removeItem('aria_jwt'); setToken(''); }}>خروج</button>
      </header>
      {toast && <div style={{ background: '#dcfce7', padding: 10, borderRadius: 8, marginBottom: 12 }}>{toast}</div>}
      <div style={{ display: 'flex', gap: 8, marginBottom: 14 }}>
        {sections.map(s => (
          <button key={s.id} onClick={() => setActiveSectionId(s.id)} style={{
            padding: '8px 16px', borderRadius: 20, border: 0,
            background: activeSectionId === s.id ? '#0f172a' : '#e2e8f0', color: activeSectionId === s.id ? '#fff' : '#0f172a',
          }}>{s.name}</button>
        ))}
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(145px, 1fr))', gap: 12 }}>
        {tables.filter(t => activeSectionId === null || t.sectionId === activeSectionId).map(t => (
          <button key={t.id} onClick={() => void openTable(t)} style={{
            padding: 16, borderRadius: 12, textAlign: 'center', fontWeight: 'bold', cursor: 'pointer',
            background: t.status === 'Occupied' ? '#fee2e2' : '#dcfce7',
            border: `2px solid ${t.status === 'Occupied' ? '#ef4444' : '#22c55e'}`,
          }}>
            <div>{t.name}</div>
            <div style={{ fontSize: 12, marginTop: 6 }}>{t.status === 'Occupied' ? 'اشغال (باز کردن)' : 'آزاد'}</div>
          </button>
        ))}
      </div>
    </div>
  );
}

ReactDOM.createRoot(document.getElementById('root')!).render(<React.StrictMode><App /></React.StrictMode>);
