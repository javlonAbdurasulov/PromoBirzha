import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { PortfolioItem } from '@/shared/api/types';
import { PortfolioGrid } from './PortfolioGrid';

const work = (id: string, over: Partial<PortfolioItem> = {}): PortfolioItem => ({
  id,
  url: `https://www.instagram.com/reel/${id}abcde/`,
  platform: 'instagram',
  caption: `Комментарий ${id}`,
  views: null,
  coverUrl: null,
  fromDeal: false,
  dealOn: null,
  ...over,
});
const frame = (id: string) => screen.getByTitle(`Комментарий ${id}`);

describe('работы из Instagram: обложка и видео с одного нажатия', () => {
  it('нажали внутри окна — открылся просмотр, а окно то же самое: видео не начинается заново', async () => {
    render(<PortfolioGrid items={[work('A1'), work('B2')]} />);
    const before = frame('A1');
    before.focus();
    fireEvent.blur(window);

    const viewer = await screen.findByRole('dialog', { name: 'Работа 1 из 2, Instagram' });
    expect(frame('A1')).toBe(before);
    expect(before.parentElement).toHaveClass('live-work--open');
    expect(within(viewer).getByText('Комментарий A1')).toBeInTheDocument();
    expect(viewer.querySelector('iframe')).toBeNull();
  });

  it('закрыли или перелистнули — прежнее окно загружается заново, и видео замолкает', async () => {
    const user = userEvent.setup();
    render(<PortfolioGrid items={[work('A1'), work('B2')]} />);
    const first = frame('A1');
    await user.click(screen.getByRole('button', { name: 'Открыть: Комментарий A1, Instagram' }));
    expect(screen.getByRole('button', { name: 'Закрыть' })).toHaveFocus();
    await user.click(screen.getByRole('button', { name: 'Следующая работа' }));
    expect(screen.getByRole('dialog', { name: 'Работа 2 из 2, Instagram' })).toBeInTheDocument();
    expect(frame('A1')).not.toBe(first);

    const second = frame('B2');
    await user.keyboard('{Escape}');
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(frame('B2')).not.toBe(second);
  });

  it('карточка той же формы, что видео: YouTube лежит, рилс и Shorts стоят', () => {
    render(
      <PortfolioGrid
        items={[work('A1'), work('B2', { platform: 'youTube', url: 'https://youtu.be/dQw4w9WgXcQ' }), work('C3', { platform: 'youTube', url: 'https://www.youtube.com/shorts/dQw4w9WgXcQ' })]}
      />,
    );
    expect(screen.getAllByRole('listitem').map((item) => item.classList.contains('public-work--wide'))).toEqual([false, true, false]);
  });

  it('своя обложка блогера важнее кадра с площадки', () => {
    const { container } = render(<PortfolioGrid items={[work('A1', { coverUrl: '/api/files/1' })]} />);
    expect(container.querySelector('.public-work__own img')).toHaveAttribute('src', '/api/files/1');
  });
});
