import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { DEMO_BLOGGER_ID } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { renderApp } from '@/test/renderApp';

describe('публичный профиль блогера', () => {
  it('открывается без входа: площадка в строку, охват с пояснением, цены, даты', async () => {
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}?tab=prices`);

    // Крупно — основной @аккаунт, имя — под ним; основная площадка — первой в списке.
    expect(await screen.findByRole('heading', { level: 1, name: '@dilnoza_eats' })).toBeInTheDocument();
    expect(screen.getByText('Дилноза Каримова')).toBeInTheDocument();
    const rows = within(screen.getByRole('region', { name: 'Площадки и цены' })).getAllByRole('listitem');
    expect(within(rows[0] as HTMLElement).getByText('основной')).toBeInTheDocument();
    expect(screen.getByText(/Модератор подтвердил/)).toBeInTheDocument();

    const telegram = screen.getByRole('link', { name: /@dilnoza_eats/ }).closest('li') as HTMLElement;
    expect(within(telegram).getByText('≈ 12,4 тыс. просмотров')).toBeInTheDocument();
    expect(within(telegram).getByText('по скриншотам')).toBeInTheDocument();
    expect(within(telegram).getByText(/1,2\sмлн\sсум/)).toBeInTheDocument();

    const instagram = screen.getByRole('link', { name: /@dilnoza\.eats/ }).closest('li') as HTMLElement;
    expect(within(instagram).getByText('Владение аккаунтом ещё не подтверждено')).toBeInTheDocument();
    expect(within(instagram).getByText('со слов блогера')).toBeInTheDocument();

    // У каждой площадки — на какое число цифры; старые помечены.
    expect(within(telegram).getByText(/^Цифры на /)).toBeInTheDocument();
    expect(within(telegram).queryByText(/давно не обновлялось/)).not.toBeInTheDocument();
    expect(within(instagram).getByText(/давно не обновлялось/)).toBeInTheDocument();

    // Свободные даты — календарём: залитые дни подписаны «свободно».
    const calendar = screen.getByRole('group', { name: 'Свободные даты блогера' });
    expect(within(calendar).getAllByRole('button', { name: /, свободно$/ }).length).toBeGreaterThan(0);
    expect(screen.getByText(/^Ближайший свободный день —/)).toBeInTheDocument();
  });

  it('«← Каталог»: открыли по ссылке — ведёт в каталог', async () => {
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);
    expect(await screen.findByRole('link', { name: 'Каталог' })).toHaveAttribute('href', '/catalog');
  });

  it('пришли из каталога с фильтрами — возвращает туда же', async () => {
    const user = userEvent.setup();
    const { router } = renderApp('/catalog?platform=telegram&sort=viewsDesc');
    const open = await screen.findByRole('link', { name: 'Профиль: @dilnoza_eats' });
    await user.click(open);

    await user.click(await screen.findByRole('link', { name: 'Каталог' }));

    expect(router.state.location.pathname).toBe('/catalog');
    expect(router.state.location.search).toBe('?platform=telegram&sort=viewsDesc');
  });

  it('несуществующий профиль', async () => {
    renderApp('/bloggers/0190f7a4-9999-7000-8000-000000000009');
    expect(await screen.findByText('Блогер не найден')).toBeInTheDocument();
  });

  it('открытие профиля отмечается для счётчика посетителей, значки видны рядом с доверием', async () => {
    const views: string[] = [];
    server.events.on('request:start', ({ request }) => {
      if (request.method === 'POST' && request.url.includes('/views')) views.push(new URL(request.url).pathname);
    });
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);

    const badges = await screen.findByRole('list', { name: 'Значки' });
    expect(within(badges).getByText('Надёжный')).toHaveAttribute('title', expect.stringMatching(/5 завершённых сделок/));
    expect(within(badges).getByText('Быстро отвечает')).toBeInTheDocument();
    await waitFor(() => expect(views).toEqual([`/api/bloggers/${DEMO_BLOGGER_ID}/views`]));
    server.events.removeAllListeners();
  });

  it('язык контента, лучшие работы с отметкой сделки и плеером YouTube по нажатию, блоки о себе', async () => {
    const user = userEvent.setup();
    renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);

    expect(await screen.findByText('Контент на узбекском и русском')).toBeInTheDocument();
    // По умолчанию — «Обзор»: блогер рассказал о себе.
    expect(screen.getByRole('tab', { name: 'Обзор' })).toHaveAttribute('aria-selected', 'true');
    const story = screen.getByRole('region', { name: 'Подробнее о блогере' });
    expect(within(story).getByText('Evos, Safia, Korzinka')).toBeInTheDocument();
    expect(within(story).queryByText('Как работаю')).not.toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: /^Работы/ }));
    const works = screen.getByRole('region', { name: 'Лучшие работы' });
    const items = within(works).getAllByRole('listitem');
    expect(within(items[0] as HTMLElement).getByText(/^Сделка через сайт, ноябрь 2026/)).toBeInTheDocument();
    expect(within(items[1] as HTMLElement).getByText('≈ 45 тыс. просмотров — со слов блогера')).toBeInTheDocument();
    expect(within(works).queryByTitle('Обзор уличной еды Чорсу')).not.toBeInTheDocument();

    await user.click(within(works).getByRole('button', { name: 'Смотреть: Обзор уличной еды Чорсу' }));
    expect(within(works).getByTitle('Обзор уличной еды Чорсу')).toHaveAttribute('src', expect.stringContaining('youtube-nocookie.com/embed/dQw4w9WgXcQ'));
  });

  it('вкладки: аудитория с пометкой, откуда цифры; пример к цене; вкладка в адресе', async () => {
    const user = userEvent.setup();
    const { router } = renderApp(`/bloggers/${DEMO_BLOGGER_ID}`);

    const audience = await screen.findByRole('region', { name: 'Аудитория' });
    expect(within(audience).getAllByText(/модератор сверил по скриншотам статистики/)).toHaveLength(2);
    // Instagram — как в его статистике: пол полосой, возраст его группами, города.
    expect(within(audience).getByRole('img', { name: 'женщины 64 %, мужчины 36 %' })).toBeInTheDocument();
    expect(within(within(audience).getByRole('list', { name: 'Возраст' })).getAllByRole('listitem')).toHaveLength(7);
    expect(within(audience).getByText('Ташкент — 62 %, Самарканд — 9 %')).toBeInTheDocument();
    // Telegram пол и возраст не показывает — у канала языки подписчиков.
    const languages = within(audience).getByRole('list', { name: 'Языки подписчиков' });
    expect(within(languages).getByText('Узбекский')).toBeInTheDocument();
    expect(within(languages).getByText('58 %')).toBeInTheDocument();

    // Стрелка вправо — следующая вкладка, как в обычных вкладках.
    screen.getByRole('tab', { name: 'Обзор' }).focus();
    await user.keyboard('{ArrowRight}{ArrowRight}');
    expect(screen.getByRole('tab', { name: 'Цены и даты' })).toHaveAttribute('aria-selected', 'true');
    expect(router.state.location.search).toBe('?tab=prices');
  });
});

