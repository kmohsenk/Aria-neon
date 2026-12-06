import React from 'react';

export const metadata = {
  title: 'پلتفرم ابری مدیریت رستوران آریا',
  description: 'منوی دیجیتال، سفارش آنلاین و پنل مدیریت لایسنس آریا',
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="fa" dir="rtl">
      <body style={{ margin: 0, fontFamily: 'Vazirmatn, Tahoma, sans-serif', background: '#f8fafc', color: '#0f172a' }}>
        {children}
      </body>
    </html>
  );
}
