import { SystemPage } from '@/pages/SystemPage';
import { ToastProvider } from '@/shared/ui';

export function App() {
  return (
    <ToastProvider>
      <SystemPage />
    </ToastProvider>
  );
}
