'use client';

import { useEffect, useState } from 'react';
import { useParams } from 'next/navigation';

const API = process.env.NEXT_PUBLIC_CLOUD_API_URL || 'http://localhost:8000';

const STATUS_LABELS: Record<string, string> = {
  PENDING_PAYMENT: 'در انتظار پرداخت آنلاین',
  PENDING_ACCEPTANCE: 'ارسال شده — در انتظار تایید رستوران',
  ACCEPTED: 'تایید شد',
  PREPARING: 'در حال آماده‌سازی در آشپزخانه',
  READY: 'آماده تحویل',
  COMPLETED: 'تکمیل شده',
  REJECTED: 'رد شده',
};

interface OrderStatusData {
  order_code: string;
  status: string;
  payment_status: string;
  total_amount: number;
  items: { name: string; quantity: number; line_total: number }[];
}

export default function TrackOrderPage() {
  const params = useParams<{ slug: string; orderCode: string }>();
  const [order, setOrder] = useState<OrderStatusData | null>(null);

  useEffect(() => {
    if (!params?.slug || !params?.orderCode) return;
    const load = () => {
      fetch(`${API}/api/v1/public/${params.slug}/orders/${params.orderCode}`)
        .then(r => (r.ok ? r.json() : null))
        .then(setOrder)
        .catch(() => {});
    };
    load();
    const id = setInterval(load, 8000);
    return () => clearInterval(id);
  }, [params?.slug, params?.orderCode]);

  if (!order) return <main style={{ padding: 24 }}>در حال دریافت وضعیت سفارش...</main>;

  return (
    <main style={{ maxWidth: 560, margin: '32px auto', padding: 24, background: '#fff', borderRadius: 16 }}>
      <h2 style={{ marginTop: 0 }}>پیگیری سفارش {order.order_code}</h2>
      <div style={{ padding: 14, borderRadius: 10, background: '#eff6ff', border: '1px solid #93c5fd', fontWeight: 'bold', marginBottom: 16 }}>
        وضعیت فعلی: {STATUS_LABELS[order.status] || order.status}
      </div>
      {order.items.map((it, idx) => (
        <div key={idx} style={{ display: 'flex', justifyContent: 'space-between', padding: '6px 0', borderBottom: '1px solid #f1f5f9' }}>
          <span>{it.quantity}× {it.name}</span>
          <span>{Math.round(it.line_total / 10).toLocaleString('fa-IR')} تومان</span>
        </div>
      ))}
      <div style={{ marginTop: 14, fontWeight: 'bold', fontSize: 18 }}>
        مبلغ کل: {Math.round(order.total_amount / 10).toLocaleString('fa-IR')} تومان ({order.payment_status === 'PAID' ? 'پرداخت شده' : 'پرداخت در محل'})
      </div>
    </main>
  );
}
