import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { Button } from './Button';
import { Modal } from './Modal';
import { TextField } from './TextField';
import { ToastProvider } from './toast';
import { useToast } from './toastContext';

describe('Button', () => {
  it('в состоянии loading заблокирована и не принимает повторный клик', async () => {
    const onClick = vi.fn();
    const user = userEvent.setup();
    render(
      <Button loading onClick={onClick}>
        Оплатить
      </Button>,
    );

    const button = screen.getByRole('button', { name: /Оплатить/ });
    expect(button).toBeDisabled();
    await user.click(button);
    expect(onClick).not.toHaveBeenCalled();
  });
});

describe('TextField', () => {
  it('связывает подпись и ошибку с полем для экранного читателя', () => {
    render(<TextField label="Бюджет" error="Бюджет должен быть больше нуля" />);

    const input = screen.getByLabelText('Бюджет');
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(input).toHaveAccessibleDescription('Бюджет должен быть больше нуля');
  });
});

describe('Modal', () => {
  function Harness() {
    const [open, setOpen] = useState(false);
    return (
      <>
        <Button onClick={() => setOpen(true)}>Открыть</Button>
        <Modal open={open} title="Подтверждение" onClose={() => setOpen(false)}>
          <p>Текст</p>
        </Modal>
      </>
    );
  }

  it('открывается с заголовком и закрывается кнопкой', async () => {
    const user = userEvent.setup();
    render(<Harness />);

    await user.click(screen.getByRole('button', { name: 'Открыть' }));
    expect(screen.getByRole('heading', { name: 'Подтверждение' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Закрыть' }));
    expect(screen.queryByRole('heading', { name: 'Подтверждение' })).not.toBeInTheDocument();
  });
});

describe('Toast', () => {
  function Trigger() {
    const toast = useToast();
    return <Button onClick={() => toast.show('Отклик отправлен', 'success')}>Показать</Button>;
  }

  it('показывает уведомление и скрывает его по кнопке', async () => {
    const user = userEvent.setup();
    render(
      <ToastProvider>
        <Trigger />
      </ToastProvider>,
    );

    await user.click(screen.getByRole('button', { name: 'Показать' }));
    expect(screen.getByText('Отклик отправлен')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Скрыть уведомление' }));
    expect(screen.queryByText('Отклик отправлен')).not.toBeInTheDocument();
  });

  it('вне провайдера даёт понятную ошибку', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    expect(() => render(<Trigger />)).toThrow(/ToastProvider/);
  });
});
