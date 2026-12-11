import { act, render, screen } from '@testing-library/react';
import { OfflineBanner } from './OfflineBanner';

describe('нет интернета', () => {
  afterEach(() => vi.restoreAllMocks());

  it('плашка появляется, когда связь пропала, и исчезает, когда вернулась', () => {
    const online = vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(true);
    render(<OfflineBanner />);
    expect(screen.queryByRole('status')).not.toBeInTheDocument();

    online.mockReturnValue(false);
    act(() => void window.dispatchEvent(new Event('offline')));
    expect(screen.getByRole('status')).toHaveTextContent(/Нет интернета/);

    online.mockReturnValue(true);
    act(() => void window.dispatchEvent(new Event('online')));
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
  });
});
