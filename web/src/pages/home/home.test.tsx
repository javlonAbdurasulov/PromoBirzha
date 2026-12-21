import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { mockSignedIn } from '@/mocks/auth';
import { startSession } from '@/shared/auth';
import { renderApp } from '@/test/renderApp';

describe('главная', () => {
  it('гость видит поиск, подборки, тематики, как проходит сделка и блогеров из каталога', async () => {
    await startSession();
    renderApp('/');

    expect(await screen.findByRole('heading', { level: 1, name: /Реклама у.блогеров Узбекистана/ })).toBeInTheDocument();
    expect(screen.getByRole('search', { name: 'Поиск блогеров' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Найти блогера' })).toHaveAttribute('href', '/catalog');
    expect(screen.getByRole('link', { name: 'Я блогер' })).toHaveAttribute('href', '/register?as=blogger');
    expect(screen.getByRole('link', { name: 'Зарегистрировать компанию' })).toHaveAttribute('href', '/register?as=company');

    const quick = screen.getByRole('navigation', { name: 'Быстрый подбор' });
    expect(within(quick).getByRole('link', { name: 'Ташкент' })).toHaveAttribute('href', '/catalog?city=%D0%A2%D0%B0%D1%88%D0%BA%D0%B5%D0%BD%D1%82');
    expect(within(quick).getByRole('link', { name: 'Только подтверждённые' })).toHaveAttribute('href', '/catalog?verifiedOnly=true');

    const topics = screen.getByRole('list', { name: 'Тематики' });
    expect(within(topics).getByRole('link', { name: 'Еда и рестораны' })).toHaveAttribute('href', '/catalog?topic=food');
    expect(within(topics).getAllByRole('listitem')).toHaveLength(10);

    const steps = screen.getByRole('region', { name: 'Как проходит сделка' });
    expect(within(steps).getAllByRole('listitem')).toHaveLength(4);

    const featured = await screen.findByRole('region', { name: 'Сейчас в каталоге' });
    expect(within(featured).getAllByRole('article').length).toBeGreaterThan(0);
    expect(screen.queryByText('Все сервисы работают')).not.toBeInTheDocument();
  });

  it('поиск с главной открывает каталог с площадкой и тематикой, «Все тематики» раскрывает список', async () => {
    const user = userEvent.setup();
    await startSession();
    const { router } = renderApp('/');

    await user.click(await screen.findByRole('button', { name: 'Все тематики (20)' }));
    expect(within(screen.getByRole('list', { name: 'Тематики' })).getAllByRole('listitem')).toHaveLength(20);
    expect(screen.getByRole('button', { name: 'Свернуть' })).toHaveAttribute('aria-expanded', 'true');

    const search = screen.getByRole('search', { name: 'Поиск блогеров' });
    await user.selectOptions(within(search).getByLabelText('Площадка'), 'Instagram');
    await user.selectOptions(within(search).getByLabelText('Тематика'), 'Красота');
    await user.click(within(search).getByRole('button', { name: 'Найти блогеров' }));

    await waitFor(() => expect(router.state.location.pathname).toBe('/catalog'));
    expect(router.state.location.search).toBe('?platform=instagram&topic=beauty');
    expect(await screen.findByRole('heading', { name: /^Нашли/ })).toBeInTheDocument();
    expect(screen.getByLabelText('Тематика')).toHaveValue('beauty');
  });

  it('вошедший видит главную сайта без блоков регистрации, в шапке — название компании, а не почта', async () => {
    mockSignedIn('company@example.com');
    await startSession();
    const { router } = renderApp('/');

    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/');
    expect(screen.getByRole('search', { name: 'Поиск блогеров' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Я блогер' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Зарегистрировать компанию' })).not.toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Аккаунт: Компания' })).toBeInTheDocument();
    expect(screen.queryByText('company@example.com', { selector: '.appbar *' })).not.toBeInTheDocument();
  });

  it('регистрация с главной уже знает роль', async () => {
    await startSession();
    renderApp('/register?as=company');
    expect(await screen.findByRole('radio', { name: /Компания/ })).toBeChecked();
  });

  it('площадка в цифрах и подборки во вкладках: лидеры по тематике, быстро отвечают, свободны, новые', async () => {
    const user = userEvent.setup();
    await startSession();
    renderApp('/');

    const counters = await screen.findByRole('region', { name: 'Площадка в цифрах' });
    expect(within(counters).getByText('блогеров в каталоге')).toBeInTheDocument();
    expect(within(counters).getByText(/оплачено блогерам через сайт/)).toBeInTheDocument();

    const picks = screen.getByRole('region', { name: 'Подборки' });
    expect(within(picks).getByRole('tab', { name: 'Лидеры месяца' })).toHaveAttribute('aria-selected', 'true');
    expect(within(picks).getByText('Больше всего завершённых сделок за 30 дней.')).toBeInTheDocument();
    expect(within(picks).getAllByText(/за 30 дней$/).length).toBeGreaterThan(0);

    await user.click(within(picks).getByRole('button', { name: 'Технологии' }));
    expect(within(picks).getByRole('button', { name: 'Технологии' })).toHaveAttribute('aria-pressed', 'true');
    expect(within(picks).getAllByRole('link', { name: /^Профиль: @/ })).toHaveLength(1);

    await user.click(within(picks).getByRole('tab', { name: 'Быстро отвечают' }));
    expect(within(picks).getByText(/Отвечает за 12 мин, по 4 заявкам/)).toBeInTheDocument();

    expect(await within(picks).findByRole('tab', { name: 'Свободны на неделе' })).toBeInTheDocument();
    await user.click(within(picks).getByRole('tab', { name: 'Новые' }));
    expect(within(picks).getAllByText(/^На сайте с /).length).toBeGreaterThan(0);

    const popular = screen.getByText(/Чаще всего ищут за 7 дней/).closest('p') as HTMLElement;
    expect(within(popular).getByRole('link', { name: 'Еда и рестораны' })).toHaveAttribute('href', '/catalog?topic=food');
  });
});

