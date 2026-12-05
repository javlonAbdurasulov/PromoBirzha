import { Copy, FileText, RotateCcw, Send, ShieldCheck } from 'lucide-react';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { AccountMenu } from '@/app/AppShell';
import { AvailabilityPicker, BloggerRow } from '@/entities';
import { fetchReadiness, type HealthStatus } from '@/shared/api/health';
import { ApiError } from '@/shared/api/problem';
import { formatOnDate } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import {
  Button,
  Card,
  EmptyState,
  ErrorState,
  Modal,
  Select,
  Skeleton,
  TextField,
  useToast,
  type ButtonProps,
} from '@/shared/ui';
import { demoBloggers, demoWeek } from './demoCatalog';
import './SystemPage.css';

type LoadState =
  | { kind: 'loading' }
  | { kind: 'ready'; status: HealthStatus }
  | { kind: 'error'; error: ApiError };

const STATUS_TEXT: Record<HealthStatus, string> = {
  Healthy: 'Все сервисы работают',
  Degraded: 'Работает с ограничениями',
  Unhealthy: 'Часть сервисов недоступна',
};

const STATUS_HINT: Record<HealthStatus, string> = {
  Healthy: 'База данных, кэш, очереди и хранилище файлов отвечают.',
  Degraded: 'API отвечает, но одна из зависимостей работает медленно.',
  Unhealthy: 'Проверьте контейнеры командой docker compose ps и запустите остановленные.',
};

const VARIANTS: { variant: NonNullable<ButtonProps['variant']>; name: string; label: string }[] = [
  { variant: 'primary', name: 'Главная', label: 'Оплатить' },
  { variant: 'secondary', name: 'Второстепенная', label: 'Сохранить' },
  { variant: 'ghost', name: 'Тихая', label: 'Копировать' },
  { variant: 'danger', name: 'Необратимая', label: 'Отменить' },
];

const STATES: { name: string; className?: string; disabled?: boolean; loading?: boolean }[] = [
  { name: 'Обычная' },
  { name: 'Наведение', className: 'is-hover' },
  { name: 'Нажатие', className: 'is-active' },
  { name: 'Фокус', className: 'is-focus' },
  { name: 'Недоступна', disabled: true },
  { name: 'Загрузка', loading: true },
];

const SAMPLE_ERROR = new ApiError('problem', 'На сервере что-то пошло не так. Мы уже видим ошибку.', {
  status: 500,
  traceId: '39c87598db4c05d519f12ecd48a30b1f',
});

const OFFER_PRICE = { amount: '120000000', currency: 'UZS' };

/** Неразрывный пробел: предлоги и союзы не остаются в конце строки, числа не рвутся. */
const NB = String.fromCharCode(0x00a0);

/** Служебная страница фазы 00: состояние API и витрина дизайн-системы. Пользователи её не увидят. */
export function SystemPage() {
  const [state, setState] = useState<LoadState>({ kind: 'loading' });
  const [sending, setSending] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const week = useMemo(() => demoWeek(), []);
  const bloggers = useMemo(() => demoBloggers(), []);
  const [chosenDate, setChosenDate] = useState<string | null>(() => week.find((d) => d.status !== 'booked')?.date ?? null);
  const toast = useToast();

  // setState вызывается только в колбэках промиса, а не синхронно в эффекте.
  const load = useCallback((signal?: AbortSignal) => {
    fetchReadiness(signal)
      .then((status) => setState({ kind: 'ready', status }))
      .catch((error: unknown) => {
        if (error instanceof DOMException && error.name === 'AbortError') return;
        setState({
          kind: 'error',
          error: error instanceof ApiError ? error : new ApiError('unexpected', 'Неизвестная ошибка.'),
        });
      });
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const sendOffer = () => {
    setSending(true);
    window.setTimeout(() => {
      setSending(false);
      toast.show('Отклик отправлен. Блогер ответит в течение суток.', 'success');
    }, 1200);
  };

  return (
    <div className="shell">
      <header className="topbar">
        <span className="brand">ПромоБиржа</span>
        <AccountMenu />
      </header>

      <main>
        <section className="hero" aria-labelledby="hero-title">
          <h1 id="hero-title" className="hero__title">
            {`Реклама у${NB}блогеров по${NB}свободным датам и${NB}честной цене`}
          </h1>
          <p className="hero__lead">
            {`Компания выбирает дату и${NB}бюджет. Деньги лежат на${NB}платформе и${NB}уходят блогеру, когда пост вышел.`}
          </p>
          <Card level="panel" className="booking">
            <div className="booking__head">
              <div>
                <p className="booking__who">Дилноза Каримова</p>
                <p className="booking__format">Пост в{NB}Telegram-канале, закреп на{NB}24 часа</p>
              </div>
              <p className="booking__price">{formatMoney(OFFER_PRICE)}</p>
            </div>
            <AvailabilityPicker days={week} value={chosenDate} onChange={setChosenDate} />
            <div className="booking__actions">
              <Button
                disabled={!chosenDate}
                onClick={() =>
                  chosenDate && toast.show(`Заявка ${formatOnDate(chosenDate)} отправлена блогеру.`, 'success')
                }
              >
                {chosenDate ? `Забронировать ${formatOnDate(chosenDate)}` : 'Выберите дату'}
              </Button>
            </div>
            <p className="booking__escrow">
              <ShieldCheck size={18} strokeWidth={1.75} aria-hidden="true" />
              Деньги лежат на{NB}платформе. Блогер получит их, когда пост выйдет и{NB}вы его подтвердите.
            </p>
          </Card>
        </section>

        <section className="row" aria-labelledby="catalog">
          <h2 id="catalog" className="row__title">
            Каталог
          </h2>
          <div className="row__body">
            <p className="catalog__filter">
              Пост в{NB}Telegram-канале, до{NB}2{NB}000{NB}000 сум. Просмотры{NB}— в{NB}среднем на{NB}один пост за{NB}последние 30 дней.
            </p>
            <div className="catalog__list">
              {bloggers.map((blogger) => (
                <BloggerRow
                  key={blogger.id}
                  blogger={blogger}
                  action={
                    <Button onClick={() => toast.show(`Открываем календарь: ${blogger.name}.`)} disabled={!blogger.nearestFreeDate}>
                      Выбрать дату
                    </Button>
                  }
                />
              ))}
            </div>
          </div>
        </section>

        <section className="row" aria-labelledby="api-status">
          <h2 id="api-status" className="row__title">
            Подключение к API
          </h2>
          <div className="row__body">
            <Card level="panel">
              {state.kind === 'loading' && (
                <div aria-label="Проверяем API" className="api-loading">
                  <Skeleton width="45%" height={28} />
                  <Skeleton width="70%" height={16} />
                </div>
              )}
              {state.kind === 'ready' && (
                <div className={`api api--${state.status.toLowerCase()}`}>
                  <span className="api__dot" aria-hidden="true" />
                  <div>
                    <p className="api__title">{STATUS_TEXT[state.status]}</p>
                    <p className="api__hint">{STATUS_HINT[state.status]}</p>
                  </div>
                </div>
              )}
              {state.kind === 'error' && (
                <ErrorState
                  error={state.error}
                  title="Не удалось проверить API"
                  onRetry={() => {
                    setState({ kind: 'loading' });
                    load();
                  }}
                />
              )}
            </Card>
          </div>
        </section>

        <section className="row" aria-labelledby="money">
          <h2 id="money" className="row__title">
            Деньги
          </h2>
          <div className="row__body money">
            <p className="money__note">
              Сервер присылает сумму целым числом тийинов, клиент только показывает её. Тийины видны, только если они есть.
            </p>
            <dl className="money__list">
              <div>
                <dt>100 000 тийинов</dt>
                <dd>{formatMoney({ amount: '100000', currency: 'UZS' })}</dd>
              </div>
              <div>
                <dt>150 000 050 тийинов</dt>
                <dd>{formatMoney({ amount: '150000050', currency: 'UZS' })}</dd>
              </div>
            </dl>
          </div>
        </section>

        <section className="row" aria-labelledby="buttons">
          <h2 id="buttons" className="row__title">
            Кнопки
          </h2>
          <div className="row__body">
            <div className="actions">
              <Button
                loading={sending}
                loadingLabel="Отправляем отклик"
                icon={<Send size={18} strokeWidth={1.75} aria-hidden="true" />}
                onClick={sendOffer}
              >
                Откликнуться за {formatMoney(OFFER_PRICE)}
              </Button>
              <Button
                variant="secondary"
                icon={<FileText size={18} strokeWidth={1.75} aria-hidden="true" />}
                onClick={() => toast.show('Черновик брифа сохранён.')}
              >
                Сохранить черновик
              </Button>
              <Button
                variant="ghost"
                icon={<Copy size={18} strokeWidth={1.75} aria-hidden="true" />}
                onClick={() => toast.show('Ссылка на профиль блогера скопирована.')}
              >
                Скопировать ссылку
              </Button>
              <Button variant="danger" onClick={() => setConfirmOpen(true)}>
                Отменить отклик
              </Button>
            </div>

            <div className="matrix" role="region" aria-label="Все состояния кнопок" tabIndex={0}>
              <table className="matrix__table">
                <thead>
                  <tr>
                    <th scope="col">
                      <span className="visually-hidden">Вид кнопки</span>
                    </th>
                    {STATES.map((s) => (
                      <th key={s.name} scope="col">
                        {s.name}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {VARIANTS.map((v) => (
                    <tr key={v.variant}>
                      <th scope="row">{v.name}</th>
                      {STATES.map((s) => (
                        <td key={s.name}>
                          <Button
                            variant={v.variant}
                            tabIndex={-1}
                            {...(s.className !== undefined && { className: s.className })}
                            {...(s.disabled !== undefined && { disabled: s.disabled })}
                            {...(s.loading !== undefined && { loading: s.loading })}
                          >
                            {v.label}
                          </Button>
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </section>

        <section className="row" aria-labelledby="fields">
          <h2 id="fields" className="row__title">
            Поля
          </h2>
          <div className="row__body fields">
            <TextField
              label="Бюджет на рекламу, сум"
              inputMode="numeric"
              placeholder={`например, 1${NB}500${NB}000`}
              hint="Покажем блогеров, которые укладываются в бюджет"
            />
            <TextField
              label="Бюджет на рекламу, сум"
              inputMode="numeric"
              defaultValue="0"
              error={`Укажите бюджет больше нуля, например 1${NB}500${NB}000`}
            />
            <Select
              label="Площадка"
              placeholder="Выберите площадку"
              hint="Где блогер опубликует рекламу"
              options={[
                { value: 'telegram', label: 'Telegram' },
                { value: 'youtube', label: 'YouTube' },
                { value: 'tiktok', label: 'TikTok' },
                { value: 'instagram', label: 'Instagram' },
              ]}
            />
            <TextField label="Валюта" value="Узбекский сум, UZS" disabled readOnly hint="Пока платформа работает только в сумах" />
          </div>
        </section>

        <section className="row" aria-labelledby="states">
          <h2 id="states" className="row__title">
            Пусто, ошибка, загрузка
          </h2>
          <div className="row__body states">
            <Card>
              <EmptyState
                title="Под ваш бюджет на этой неделе дат нет"
                description={`У${NB}12 блогеров в${NB}нише «еда» есть свободные даты на${NB}следующей неделе.`}
                action={<Button variant="secondary">Показать следующую неделю</Button>}
              />
            </Card>
            <Card>
              <ErrorState error={SAMPLE_ERROR} title="Не удалось загрузить каталог" onRetry={() => toast.show('Повторяем запрос.')} />
            </Card>
            <Card className="blogger-skeleton" aria-label="Загружаем карточку блогера">
              <Skeleton width={56} height={56} />
              <div className="blogger-skeleton__lines">
                <Skeleton width="60%" height={18} />
                <Skeleton width="40%" height={14} />
                <Skeleton width="80%" height={14} />
              </div>
            </Card>
          </div>
        </section>
      </main>

      <footer className="footer">
        <p>Служебная страница фазы 00. Пользователи её не увидят: здесь проверяются стиль и состояния компонентов.</p>
        <Button variant="ghost" icon={<RotateCcw size={16} strokeWidth={1.75} aria-hidden="true" />} onClick={() => load()}>
          Проверить API ещё раз
        </Button>
      </footer>

      <Modal
        open={confirmOpen}
        title="Отменить отклик на заказ?"
        onClose={() => setConfirmOpen(false)}
        actions={
          <>
            <Button variant="secondary" onClick={() => setConfirmOpen(false)}>
              Оставить отклик
            </Button>
            <Button
              variant="danger"
              onClick={() => {
                setConfirmOpen(false);
                toast.show('Отклик отменён.', 'error');
              }}
            >
              Отменить отклик
            </Button>
          </>
        }
      >
        <p>Компания «Lazzat Food» больше не увидит ваш отклик и цену. Откликнуться снова можно, пока заказ открыт.</p>
      </Modal>
    </div>
  );
}
