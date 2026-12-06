import Link from 'next/link';

export default function HomePage() {
  return (
    <main style={{ maxWidth: 800, margin: '64px auto', padding: 24, background: '#fff', borderRadius: 16 }}>
      <h1>پلتفرم ابری نرم‌افزار مدیریت رستوران آریا</h1>
      <p>سرویس مستقل منوی دیجیتال (QR)، سفارش آنلاین و پنل صدور لایسنس ماژولار.</p>
      <div style={{ display: 'flex', gap: 12, marginTop: 24 }}>
        <Link href="/vendor" style={{ padding: '12px 20px', background: '#0f172a', color: '#fff', borderRadius: 10, textDecoration: 'none' }}>
          پنل فروشنده و صدور لایسنس
        </Link>
        <Link href="/aria-tehran" style={{ padding: '12px 20px', background: '#2563eb', color: '#fff', borderRadius: 10, textDecoration: 'none' }}>
          نمونه منوی دیجیتال رستوران
        </Link>
      </div>
    </main>
  );
}
