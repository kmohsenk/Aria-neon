'use client';

import { useState } from 'react';

const API = process.env.NEXT_PUBLIC_CLOUD_API_URL || 'http://localhost:8000';
const ALL_MODULES = ['Inventory', 'Purchasing', 'HR', 'WaiterApp', 'KDS', 'Loyalty', 'Sms', 'CloudSync'];

export default function VendorPanelPage() {
  const [customerName, setCustomerName] = useState('');
  const [hwHashesInput, setHwHashesInput] = useState('');
  const [selectedModules, setSelectedModules] = useState<string[]>(['WaiterApp', 'KDS']);
  const [issuedResult, setIssuedResult] = useState<{ license_key: string; signed_blob?: string } | null>(null);
  const [error, setError] = useState('');

  const toggleModule = (m: string) =>
    setSelectedModules(prev => (prev.includes(m) ? prev.filter(x => x !== m) : [...prev, m]));

  const issueLicense = async () => {
    setError('');
    try {
      const hw_hashes = hwHashesInput.trim() ? hwHashesInput.split(',').map(s => s.trim()).filter(Boolean) : null;
      const res = await fetch(`${API}/api/v1/vendor/licenses`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ customer_name: customerName, modules: selectedModules, hw_hashes }),
      });
      if (!res.ok) throw new Error('خطا در صدور لایسنس');
      setIssuedResult(await res.json());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'خطای نامشخص');
    }
  };

  return (
    <main style={{ maxWidth: 820, margin: '32px auto', padding: 24, background: '#fff', borderRadius: 16 }}>
      <h1>پنل فروشنده — صدور لایسنس ماژولار آریا</h1>
      <div style={{ display: 'grid', gap: 14 }}>
        <label>
          نام رستوران / مشتری:
          <input value={customerName} onChange={e => setCustomerName(e.target.value)} style={{ width: '100%', padding: 10, marginTop: 4 }} />
        </label>
        <div>
          <div style={{ marginBottom: 6, fontWeight: 'bold' }}>ماژول‌های اختیاری (هسته Core همیشه فعال است):</div>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>
            {ALL_MODULES.map(m => (
              <label key={m} style={{ padding: '6px 12px', border: '1px solid #cbd5e1', borderRadius: 8, cursor: 'pointer' }}>
                <input type="checkbox" checked={selectedModules.includes(m)} onChange={() => toggleModule(m)} /> {m}
              </label>
            ))}
          </div>
        </div>
        <label>
          هش‌های سخت‌افزاری (اختیاری — برای صدور کد فعال‌سازی آفلاین با کاما جدا کنید):
          <input value={hwHashesInput} onChange={e => setHwHashesInput(e.target.value)} style={{ width: '100%', padding: 10, marginTop: 4 }} />
        </label>
        <button onClick={issueLicense} style={{ padding: 12, background: '#0f172a', color: '#fff', border: 0, borderRadius: 10, fontWeight: 'bold' }}>
          صدور لایسنس
        </button>
        {error && <p style={{ color: '#dc2626' }}>{error}</p>}
        {issuedResult && (
          <div style={{ background: '#f0fdf4', padding: 16, borderRadius: 10, border: '1px solid #86efac' }}>
            <div><strong>کلید فعال‌سازی آنلاین:</strong> <code>{issuedResult.license_key}</code></div>
            {issuedResult.signed_blob && (
              <div style={{ marginTop: 10 }}>
                <strong>کد/فایل فعال‌سازی آفلاین (.arialic):</strong>
                <textarea readOnly value={issuedResult.signed_blob} rows={4} style={{ width: '100%', marginTop: 6, direction: 'ltr' }} />
              </div>
            )}
          </div>
        )}
      </div>
    </main>
  );
}
