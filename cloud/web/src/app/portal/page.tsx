'use client';

import { useState } from 'react';

export default function RestaurantPortalPage() {
  const [slug, setSlug] = useState('aria-tehran');
  const [tableCount, setTableCount] = useState(10);
  const [origin, setOrigin] = useState('https://aria.ir');

  const tables = Array.from({ length: Math.min(50, Math.max(1, tableCount)) }, (_, i) => i + 1);

  return (
    <main style={{ maxWidth: 960, margin: '32px auto', padding: 24, background: '#fff', borderRadius: 16 }}>
      <h1>پورتال مدیریت منوی آنلاین — تولید QR میزها</h1>
      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 20 }}>
        <label>دامنه: <input value={origin} onChange={e => setOrigin(e.target.value)} style={{ padding: 8 }} /></label>
        <label>اسلاگ رستوران: <input value={slug} onChange={e => setSlug(e.target.value)} style={{ padding: 8 }} /></label>
        <label>تعداد میز: <input type="number" value={tableCount} onChange={e => setTableCount(Number(e.target.value))} style={{ padding: 8, width: 80 }} /></label>
        <button onClick={() => window.print()} style={{ padding: '8px 18px', background: '#0f172a', color: '#fff', border: 0, borderRadius: 8 }}>
          چاپ پوستر QR میزها
        </button>
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(200px, 1fr))', gap: 16 }}>
        {tables.map(num => {
          const url = `${origin.replace(/\/$/, '')}/${slug}?table=${num}`;
          const qrSrc = `https://api.qrserver.com/v1/create-qr-code/?size=160x160&data=${encodeURIComponent(url)}`;
          return (
            <div key={num} style={{ border: '2px solid #0f172a', borderRadius: 12, padding: 14, textAlign: 'center' }}>
              <h3 style={{ margin: '0 0 8px' }}>میز شماره {num}</h3>
              <img src={qrSrc} alt={`QR میز ${num}`} width={150} height={150} />
              <div style={{ fontSize: 11, color: '#475569', marginTop: 8, wordBreak: 'break-all', direction: 'ltr' }}>{url}</div>
            </div>
          );
        })}
      </div>
    </main>
  );
}
