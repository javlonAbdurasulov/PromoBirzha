import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { delay, http, HttpResponse } from 'msw';
import { server } from '@/mocks/server';
import { renderApp } from '@/test/renderApp';

async function openCatalog(path = '/catalog') {
  const view = renderApp(path);
  await screen.findByRole('heading', { name: /^Нашли/ });
  return view;
}

function lastQuery() {
  let url: URL | null = null;
  server.events.on('request:start', ({ request }) => {
    if (request.url.includes('/api/catalog/bloggers')) url = new URL(request.url);
  });
  return () => url;
}

/** Все запросы каталога: и открытые человеком, и загруженные заранее. */
function allQueries() {
  const urls: URL[] = [];
  server.events.on('request:start', ({ request }) => {
    if (request.url.includes('/api/catalog/bloggers')) urls.push(new URL(request.url));
  });
  return urls;
}

describe('каталог блогеров', () => {
  afterEach(() => server.events.removeAllListeners());

  it('открывается без входа: строки с охватом, уровнем проверки и ценой', async () => {
    await openCatalog();

    expect(screen.getByRole('heading', { name: /Нашли 11 блогеров/ })).toBeInTheDocument();
    expect(screen.getByText(/Пост в канале: цена за одно размещение/)).toBeInTheDocument();

    const dilnoza = screen.getByRole('heading', { name: '@dilnoza_eats, аккаунт подтверждён' }).closest('article') as HTMLElement;
    expect(within(dilnoza).getByText(/≈\s12\sтыс\.\sпросмотров/)).toBeInTheDocument();
    expect(within(dilnoza).getByText('по скриншотам')).toBeInTheDocument();
    expect(within(dilnoza).getByText('1 200 000 сум')).toBeInTheDocument();
    expect(within(dilnoza).getByText('закреп 24 ч, не удалять 7 дней')).toBeInTheDocument();
    expect(within(dilnoza).getByText('Новый на платформе, 0 сделок')).toBeInTheDocument();
    expect(within(dilnoza).getByRole('link', { name: 'Профиль: @dilnoza_eats' })).toHaveAttribute(
      'href',
      '/bloggers/0190f7a4-1111-7000-8000-000000000001',
    );
  });

  it('фильтр по цене в сумах уходит в API в минимальных единицах и попадает в адрес', async () => {
    const user = userEvent.setup();
    const query = lastQuery();
    const { router } = await openCatalog();

    await user.type(screen.getByLabelText('Цена до, сум'), '1000000');
    expect(screen.getByLabelText('Цена до, сум')).toHaveValue('1 000 000');

    await waitFor(() => expect(query()?.searchParams.get('maxPrice')).toBe('100000000'));
    await waitFor(() => expect(screen.queryByText('@dilnoza_eats')).not.toBeInTheDocument());
    expect(router.state.location.search).toContain('maxPrice=1000000');
  });

  it('тематика из списка уходит в запрос и в адрес, с главной приходит готовой', async () => {
    const user = userEvent.setup();
    const query = lastQuery();
    const { router } = await openCatalog();

    await user.selectOptions(screen.getByLabelText('Тематика'), 'Технологии');
    await waitFor(() => expect(query()?.searchParams.get('topic')).toBe('tech'));
    expect(await screen.findByRole('heading', { name: 'Нашли 1 блогер' })).toBeInTheDocument();
    expect(router.state.location.search).toContain('topic=tech');
  });

  it('площадка и формат: Instagram показывает форматы, формат уходит в запрос', async () => {
    const user = userEvent.setup();
    const query = lastQuery();
    await openCatalog();

    await user.click(screen.getByRole('button', { name: 'Instagram' }));
    expect(screen.getByRole('button', { name: 'Instagram' })).toHaveAttribute('aria-pressed', 'true');
    await user.click(await screen.findByRole('button', { name: 'Сторис' }));

    await waitFor(() => expect(query()?.searchParams.get('format')).toBe('story'));
    expect(await screen.findByText(/Сторис: цена за одно размещение/)).toBeInTheDocument();
    // В каталоге Instagram блогер показан аккаунтом Instagram, а не именем.
    expect(await screen.findByRole('heading', { name: '@dilnoza.eats' })).toBeInTheDocument();
  });

  it('новый список не пришёл — прежний остаётся, сверху понятная ошибка и «Повторить»', { timeout: 15_000 }, async () => {
    const user = userEvent.setup();
    renderApp('/catalog');
    expect(await screen.findByRole('link', { name: 'Профиль: @dilnoza_eats' })).toBeInTheDocument();

    server.use(http.get('/api/catalog/bloggers', () => new HttpResponse(null, { status: 503 })));
    await user.selectOptions(screen.getByLabelText('Порядок'), 'priceAsc');

    expect(await screen.findByRole('status')).toHaveTextContent('Обновляем список…');
    expect(await screen.findByText(/Ниже — результаты по прежним фильтрам/, undefined, { timeout: 10_000 })).toBeInTheDocument();
    expect(screen.queryByText('Обновляем список…')).not.toBeInTheDocument();
    // Прежний список можно открыть: он не заблокирован.
    expect(screen.getByRole('link', { name: 'Профиль: @dilnoza_eats' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить' })).toBeInTheDocument();
  });

  it('сортировка и страницы', async () => {
    const user = userEvent.setup();
    const query = lastQuery();
    const all = allQueries();
    server.use(
      http.get('/api/catalog/bloggers', ({ request }) => {
        const url = new URL(request.url);
        const page = Number(url.searchParams.get('page') ?? 1);
        return HttpResponse.json({
          items: [],
          total: 45,
          page,
          pageSize: 20,
          platform: 'telegram',
          format: 'post',
          sort: url.searchParams.get('sort') ?? 'recommended',
        });
      }),
    );
    const { router } = renderApp('/catalog');
    await screen.findByText('1–20 из 45');

    await user.selectOptions(screen.getByLabelText('Порядок'), 'priceAsc');
    await waitFor(() => expect(query()?.searchParams.get('sort')).toBe('priceAsc'));

    await user.click(screen.getByRole('button', { name: 'Дальше' }));
    expect(await screen.findByText('21–40 из 45')).toBeInTheDocument();
    expect(router.state.location.search).toContain('page=2');
    // Пока смотрят вторую страницу, третья уже загружается.
    await waitFor(() => expect(query()?.searchParams.get('page')).toBe('3'));

    // Новый фильтр — снова первая страница.
    await user.click(screen.getByRole('checkbox', { name: 'Только подтверждённые аккаунты' }));
    await waitFor(() =>
      expect(all.some((url) => url.searchParams.get('verifiedOnly') === 'true' && url.searchParams.get('page') === null)).toBe(true),
    );
    expect(router.state.location.search).not.toContain('page=');
  });

  it('по сколько на странице: выбор уходит в запрос и в адрес и запоминается', async () => {
    const user = userEvent.setup();
    const all = allQueries();
    const { router, unmount } = await openCatalog();

    await user.selectOptions(screen.getByLabelText('На странице'), 'по 10');
    expect(await screen.findByText('1–10 из 11')).toBeInTheDocument();
    expect(router.state.location.search).toContain('perPage=10');
    expect(all.some((url) => url.searchParams.get('pageSize') === '10' && url.searchParams.get('page') === null)).toBe(true);
    // Вторая страница загружена заранее.
    await waitFor(() => expect(all.some((url) => url.searchParams.get('pageSize') === '10' && url.searchParams.get('page') === '2')).toBe(true));

    // В следующий раз каталог открывается с тем же выбором.
    unmount();
    renderApp('/catalog');
    expect(await screen.findByText('1–10 из 11')).toBeInTheDocument();
    expect(screen.getByLabelText('На странице')).toHaveValue('10');
  });

  it('заранее загруженная страница помечена — сервер не считает её показом в поиске', async () => {
    const user = userEvent.setup();
    const seen: { page: string | null; prefetch: string | null }[] = [];
    server.events.on('request:start', ({ request }) => {
      if (request.url.includes('/api/catalog/bloggers')) {
        seen.push({ page: new URL(request.url).searchParams.get('page'), prefetch: request.headers.get('X-Prefetch') });
      }
    });
    await openCatalog();
    await user.selectOptions(screen.getByLabelText('На странице'), 'по 5');

    await waitFor(() => expect(seen.some((r) => r.page === '2' && r.prefetch === '1')).toBe(true));
    expect(seen.filter((r) => r.page === null).every((r) => r.prefetch === null)).toBe(true);
  });

  it('профиль начинает грузиться при наведении, а шапка видна сразу, пока остальное в пути', async () => {
    const user = userEvent.setup();
    const profiles: string[] = [];
    server.events.on('request:start', ({ request }) => {
      if (/\/api\/bloggers\/[^/]+$/.test(new URL(request.url).pathname)) profiles.push(request.url);
    });
    await openCatalog();
    const link = screen.getByRole('link', { name: 'Профиль: @dilnoza_eats' });

    await user.hover(link);
    await waitFor(() => expect(profiles).toHaveLength(1));

    // Сервер с профилем не отвечает — страница всё равно сразу показывает шапку из строки каталога.
    server.use(http.get('/api/bloggers/:profileId', async () => { await delay('infinite'); }));
    const other = screen.getAllByRole('link', { name: /^Профиль: @/ }).find((a) => a !== link) as HTMLElement;
    const handle = (other.getAttribute('aria-label') ?? '').replace('Профиль: ', '');
    await user.click(other);

    expect(await screen.findByRole('heading', { level: 1, name: handle })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Каталог/ })).toBeInTheDocument();
  });

  it('ничего не нашли — подсказка и сброс фильтров', async () => {
    const user = userEvent.setup();
    renderApp('/catalog?q=несуществующий');

    expect(await screen.findByText('С такими фильтрами никого нет')).toBeInTheDocument();
    await user.click(screen.getAllByRole('button', { name: 'Сбросить фильтры' })[1] as HTMLElement);

    expect(await screen.findByRole('heading', { name: /Нашли 11 блогеров/ })).toBeInTheDocument();
  });

  it('неподходящие фильтры в ссылке — понятное сообщение', async () => {
    server.use(
      http.get('/api/catalog/bloggers', () =>
        HttpResponse.json(
          { status: 400, title: 'Проверьте поля формы.', code: 'validation.failed', errors: { freeTo: ['Период уже прошёл.'] } },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );
    renderApp('/catalog?freeFrom=2020-01-01');

    expect(await screen.findByText('В ссылке неподходящие фильтры.')).toBeInTheDocument();
    expect(screen.getByText('Период уже прошёл.')).toBeInTheDocument();
  });
});
