import { QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { routes } from '@/app/routes';
import { queryClient } from '@/shared/api/queryClient';
import { ToastProvider } from '@/shared/ui';

/** Всё приложение в памяти на нужном адресе: маршруты, охрана, кэш и тосты — как в браузере. */
export function renderApp(path: string, state?: unknown) {
  const router = createMemoryRouter(routes, { initialEntries: [state === undefined ? path : { pathname: path, state }] });
  const view = render(
    <QueryClientProvider client={queryClient}>
      <ToastProvider>
        <RouterProvider router={router} />
      </ToastProvider>
    </QueryClientProvider>,
  );
  return { ...view, router };
}

/**
 * Код страницы загружается до тестов файла. Страницы в приложении ленивые, и без этого первый тест тратит на загрузку
 * время, отведённое на ожидание экрана: на загруженной машине CI его не хватало, хотя экран открывался правильно.
 */
export function preloadPage(load: () => Promise<unknown>) {
  beforeAll(load, 60_000);
}
