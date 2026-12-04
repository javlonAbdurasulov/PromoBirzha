import type { ReactNode } from 'react';
import { Card } from '@/shared/ui';
import './auth.css';

interface AuthLayoutProps {
  title: string;
  lead?: ReactNode;
  /** Пояснение сбоку (на телефоне — под формой): что будет дальше. */
  aside?: ReactNode;
  children: ReactNode;
}

export function AuthLayout({ title, lead, aside, children }: AuthLayoutProps) {
  return (
    <div className={aside ? 'auth auth--with-aside' : 'auth'}>
      <Card level="panel" className="auth__panel">
        <h1 className="auth__title">{title}</h1>
        {lead && <p className="auth__lead">{lead}</p>}
        {children}
      </Card>
      {aside && <aside className="auth__aside">{aside}</aside>}
    </div>
  );
}
