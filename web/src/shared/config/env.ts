/**
 * Конфигурация фронтенда. Всё из import.meta.env.VITE_* попадает в собранный JS
 * и видно любому посетителю, поэтому здесь только флаги и публичные значения, без секретов.
 */
export const env = {
  // `npm run dev:mocks` запускает Vite в режиме mocks; либо VITE_USE_MOCKS=true в своём .env.
  useMocks: import.meta.env.DEV && (import.meta.env.MODE === 'mocks' || import.meta.env.VITE_USE_MOCKS === 'true'),
} as const;
