'use client';

import { useEffect, useState } from 'react';
import { useParams } from 'next/navigation';

const API = process.env.NEXT_PUBLIC_CLOUD_API_URL || 'http://localhost:8000';

interface MenuItem { local_id: number; name: string; price: number; is_available: boolean; }
interface MenuData { restaurant: { name: string; phone: string; address: string }; online_ordering_enabled: boolean; tax_rate: number; items: MenuItem[]; }

export default function PublicRestaurantMenuPage() {
  const params = useParams<{ slug: string }>();
  const slug = params?.slug || '';
  const [menu, setMenu] = useState<MenuData | null>(null);
  const [cart, setCart] = useState<Record<number, number>>({});
  const [phone, setPhone] = useState('');
  const [name, setName] = useState('');
  const [msg, setMsg] = useState('');

  useEffect(() => {
    if (!slug) return;
    fetch(`${API}/api/v1/public/${slug}/menu`)
      .then(r => (r.ok ? r.json() : null))
      .then(setMenu)
      .catch(() => setMenu(null));
  }, [slug]);

  const addToCart = (id: number) => setCart(prev => ({ ...prev, [id]: (prev[id] || 0) + 1 }));

  const submitOrder = async () => {
    const items = Object.entries(cart).filter(([, q]) => q > 0).map(([id, quantity]) => ({ local_id: Number(id), quantity }));
    if (!items.length) return;
    const res = await fetch(`${API}/api/v1/public/${slug}/orders`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ customer_phone: phone, customer_name: name, order_type: 'TAKEAWAY', payment_method: 'ONLINE_GATEWAY', gateway_provider: 'MOCK', items }),
    });
    const data = await res.json();
    if (data.payment_url) {
      setMsg(`سفارش ${data.order.order_code} ثبت شد؛ در حال انتقال به درگاه پرداخت...`);
      window.location.href = `${API}${data.payment_url}`;
    }
  };

  if (!menu) return <main style={{ padding: 24 }}>در حال بارگذاری منوی دیجیتال...</main>;

  return (
    <main style={{ maxWidth: 680, margin: '0 auto', padding: 16, background: '#f5f7f6', minHeight: '100vh' }}>
      <header style={{ background: '#ffffff', color: '#171d1a', padding: 20, borderRadius: 16, marginBottom: 16, border: '1px solid #e8ecea' }}>
        <h1 style={{ margin: 0, color: '#0b9a3e' }}>{menu.restaurant.name}</h1>
        <p style={{ margin: '6px 0 0', color: '#66726c' }}>{menu.restaurant.address}</p>
      </header>
      <div style={{ display: 'grid', gap: 12 }}>
        {menu.items.map(it => (
          <div key={it.local_id} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', background: '#fff', padding: 16, borderRadius: 16, border: '1px solid #e8ecea' }}>
            <div>
              <div style={{ fontWeight: 'bold', color: '#171d1a' }}>{it.name}</div>
              <div style={{ color: '#0b9a3e', fontWeight: 'bold', marginTop: 4 }}>{(it.price / 10).toLocaleString('fa-IR')} تومان</div>
            </div>
            {menu.online_ordering_enabled && (
              <button onClick={() => addToCart(it.local_id)} style={{ padding: '8px 14px', background: '#ddf3e4', color: '#0b7a32', fontWeight: 'bold', border: 0, borderRadius: 10, cursor: 'pointer' }}>
                افزودن ({cart[it.local_id] || 0})
              </button>
            )}
          </div>
        ))}
      </div>
      {menu.online_ordering_enabled && Object.keys(cart).length > 0 && (
        <section style={{ marginTop: 20, background: '#fff', padding: 16, borderRadius: 16, border: '1px solid #e8ecea' }}>
          <h3>تکمیل سفارش و پرداخت آنلاین</h3>
          <input placeholder="نام و نام خانوادگی" value={name} onChange={e => setName(e.target.value)} style={{ width: '100%', padding: 10, marginBottom: 8, borderRadius: 10, border: '1px solid #e8ecea' }} />
          <input placeholder="شماره موبایل (09...)" value={phone} onChange={e => setPhone(e.target.value)} style={{ width: '100%', padding: 10, marginBottom: 12, borderRadius: 10, border: '1px solid #e8ecea' }} />
          <button onClick={submitOrder} style={{ width: '100%', padding: 12, background: '#0b9a3e', color: '#fff', border: 0, borderRadius: 12, fontWeight: 'bold', cursor: 'pointer' }}>
            پرداخت آنلاین و ثبت سفارش
          </button>
          {msg && <p>{msg}</p>}
        </section>
      )}
    </main>
  );
}
