import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from '@/app/App';
import { startSession } from '@/shared/auth';
import { env } from '@/shared/config/env';
import '@fontsource-variable/geologica/full.css';
import '@fontsource-variable/golos-text';
import '@/styles/tokens.css';
import '@/styles/global.css';

async function enableMocks() {
  // Проверка import.meta.env.DEV напрямую позволяет сборщику выкинуть MSW из продовой сборки целиком.
  if (!import.meta.env.DEV || !env.useMocks) return;
  // Заглушки подключаются только в разработке и не попадают в продовую сборку.
  const { worker } = await import('@/mocks/browser');
  await worker.start({ onUnhandledRequest: 'bypass' });
}

const container = document.getElementById('root');
if (!container) {
  throw new Error('Не найден элемент #root в index.html.');
}

void enableMocks().then(() => {
  // Восстанавливаем вход по refresh-cookie параллельно с первой отрисовкой: пока идёт проверка, экраны показывают загрузку.
  void startSession();
  createRoot(container).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
});
