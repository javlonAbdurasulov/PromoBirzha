import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ExternalLink } from 'lucide-react';
import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { formatMoment, STATUS_LABEL, STATUS_TONE } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { walletKeys } from '@/features/payments/paymentsApi';
import { todayIn } from '@/features/profile/calendar';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AccountRole, Order } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatOnDate, formatWeekdayDayMonth } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, EmptyState, ErrorState, FormAlert, Modal, Skeleton, TextArea, TextField, useToast } from '@/shared/ui';
import './orders.css';

const DAYS = { one: 'день', few: 'дня', many: 'дней' };
const HOURS = { one: 'час', few: 'часа', many: 'часов' };

/** Один заказ: условия, что сейчас происходит и что можно сделать именно вам. */
export function OrderPage() {
  const { orderId = '' } = useParams();
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : 'company';
  const order = useQuery({ queryKey: orderKeys.one(orderId), queryFn: () => ordersApi.get(orderId) });

  if (order.isPending) {
    return (
      <div className="page order">
        <Skeleton height={60} />
        <Skeleton height={240} />
      </div>
    );
  }

  if (order.isError) {
    return (
      <div className="page order">
        {order.error instanceof ApiError && order.error.status === 404 ? (
          <EmptyState title="Заказ не найден" description="Он создан в другом аккаунте или ссылка с ошибкой." />
        ) : (
          <ErrorState
            error={order.error instanceof ApiError ? order.error : new ApiError('unexpected', 'Не удалось загрузить заказ.')}
            onRetry={() => void order.refetch()}
          />
        )}
      </div>
    );
  }

  const data = order.data;
  return (
    <div className="page order">
      <Link className="order__back" to="/orders">
        Все заказы
      </Link>
      <header className="order__head">
        <h1 className="page__title">
          {formatLabel(data.platform, data.format)} {formatOnDate(data.publishOn)}
        </h1>
        <span className={`order-status order-status--${STATUS_TONE[data.status]}`}>{STATUS_LABEL[data.status]}</span>
      </header>

      <div className="order__layout">
        <div className="order__main">
          <NextStep order={data} role={role} />
          <Card className="order__section" aria-labelledby="brief-title">
            <h2 id="brief-title">Задача от заказчика</h2>
            <p className="order__brief">{data.brief}</p>
          </Card>
          {data.publicationUrl && (
            <Card className="order__section">
              <h2>Публикация</h2>
              <a className="order__link" href={data.publicationUrl} target="_blank" rel="noopener noreferrer">
                {data.publicationUrl}
                <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
                <span className="visually-hidden"> (откроется в новой вкладке)</span>
              </a>
            </Card>
          )}
        </div>

        <Card className="order__terms" aria-label="Условия">
          <Term label={role === 'blogger' ? 'Заказчик' : 'Блогер'}>
            {role === 'blogger' ? (
              data.companyName
            ) : (
              <Link to={`/bloggers/${data.bloggerProfileId}`}>{data.bloggerName}</Link>
            )}
          </Term>
          <Term label="Площадка">
            <a href={data.channelUrl} target="_blank" rel="noopener noreferrer">
              {PLATFORM_LABEL[data.platform]} @{data.handle}
            </a>
          </Term>
          <Term label="День выхода">{formatWeekdayDayMonth(data.publishOn)}</Term>
          <Term label="Условия">{terms(data)}</Term>
          <Term label="Цена">{formatMoney(data.price)}</Term>
          <Term label={role === 'blogger' ? 'Вы получите' : 'Блогер получит'}>
            {formatMoney(data.bloggerPayout)}
            <span className="order__muted"> после комиссии платформы</span>
          </Term>
        </Card>
      </div>
    </div>
  );
}

function Term({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="term">
      <span className="term__label">{label}</span>
      <span className="term__value">{children}</span>
    </div>
  );
}

function terms(order: Order): string {
  const parts: string[] = [];
  const pin = toNumber(order.pinHours);
  const keep = toNumber(order.keepDays);
  if (pin) parts.push(`закреп ${plural(pin, HOURS)}`);
  if (keep) parts.push(`не удалять ${plural(keep, DAYS)}`);
  return parts.length > 0 ? parts.join(', ') : 'без особых условий';
}

/** Что сейчас происходит и какое действие — ваше. Одно главное действие на экран. */
function NextStep({ order, role }: { order: Order; role: AccountRole }) {
  const today = todayIn('Asia/Tashkent');

  switch (order.status) {
    case 'awaitingBlogger':
      return role === 'blogger' ? (
        <BloggerAnswer order={order} />
      ) : (
        <Step title="Ждём ответа блогера">
          <p>
            {formatMoney(order.price)} заморожены на платформе. Если блогер не ответит до {formatMoment(order.respondBy)}, деньги
            вернутся на баланс.
          </p>
          <CancelButton order={order} label="Отменить заказ" />
        </Step>
      );
    case 'accepted':
      if (role === 'blogger') {
        return today >= order.publishOn ? (
          <PublishForm order={order} />
        ) : (
          <Step title="Заказ ваш">
            <p>
              День выхода — {formatWeekdayDayMonth(order.publishOn)}. В этот день опубликуйте пост и пришлите сюда ссылку на него.
            </p>
          </Step>
        );
      }
      return (
        <Step title="Блогер взял заказ">
          <p>Пост выйдет {formatWeekdayDayMonth(order.publishOn)}. Мы напишем, когда блогер пришлёт ссылку.</p>
          {today > order.publishOn && (
            <>
              <p>День выхода прошёл, а ссылки нет. Можно отменить заказ — деньги вернутся.</p>
              <CancelButton order={order} label="Отменить: пост не вышел" />
            </>
          )}
        </Step>
      );
    case 'published':
      return role === 'company' ? (
        <ConfirmStep order={order} />
      ) : (
        <Step title="Ждём проверки заказчика">
          <p>
            Оплата придёт после подтверждения, но не позже {order.autoCompleteAt ? formatMoment(order.autoCompleteAt) : 'чем через 3 дня'}.
          </p>
        </Step>
      );
    case 'completed':
      return (
        <Step title="Заказ выполнен" tone="done">
          <p>
            {role === 'blogger'
              ? `${formatMoney(order.bloggerPayout)} на вашем балансе.`
              : `Блогер получил оплату. Спасибо, что работаете через ПромоБиржу.`}
          </p>
          {role === 'blogger' && <Link to="/wallet">К балансу</Link>}
        </Step>
      );
    default:
      return (
        <Step title={STATUS_LABEL[order.status]} tone="closed">
          {order.closeReason && <p>Причина: {order.closeReason}</p>}
          <p>{role === 'company' ? `${formatMoney(order.price)} вернулись на ваш баланс.` : 'Деньги вернулись заказчику.'}</p>
        </Step>
      );
  }
}

function Step({ title, tone = 'active', children }: { title: string; tone?: 'active' | 'done' | 'closed'; children: ReactNode }) {
  return (
    <Card className={`order__step order__step--${tone}`} aria-labelledby="next-step">
      <h2 id="next-step">{title}</h2>
      {children}
    </Card>
  );
}

function useOrderUpdate() {
  const queryClient = useQueryClient();
  return async (order: Order) => {
    queryClient.setQueryData(orderKeys.one(order.id), order);
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: orderKeys.list }),
      queryClient.invalidateQueries({ queryKey: walletKeys.all }),
    ]);
  };
}

function BloggerAnswer({ order }: { order: Order }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const [declining, setDeclining] = useState(false);
  const accept = useMutation({
    mutationFn: () => ordersApi.accept(order.id),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Заказ ваш. День выхода снят со свободных.', 'success');
    },
  });

  return (
    <Step title="Новый заказ — ответьте">
      <p>
        Заказчик уже заплатил: {formatMoney(order.price)} заморожены до выхода поста. Ответьте до {formatMoment(order.respondBy)}, иначе
        заказ отменится.
      </p>
      {accept.isError && <FormAlert>{describeError(accept.error)}</FormAlert>}
      <div className="order__actions">
        <Button loading={accept.isPending} loadingLabel="Принимаем" onClick={() => accept.mutate()}>
          Принять заказ
        </Button>
        <Button variant="secondary" onClick={() => setDeclining(true)}>
          Отказаться
        </Button>
      </div>
      {declining && <DeclineDialog order={order} onClose={() => setDeclining(false)} />}
    </Step>
  );
}

function DeclineDialog({ order, onClose }: { order: Order; onClose: () => void }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const [reason, setReason] = useState('');
  const [fieldError, setFieldError] = useState<string | null>(null);
  const decline = useMutation({
    mutationFn: () => ordersApi.decline(order.id, reason.trim()),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Вы отказались. Деньги вернулись заказчику.', 'success');
      onClose();
    },
  });

  const submit = () => {
    if (reason.trim().length < 3) {
      setFieldError('Коротко объясните заказчику, почему не получится.');
      return;
    }
    setFieldError(null);
    decline.mutate();
  };

  return (
    <Modal
      open
      title="Отказаться от заказа?"
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Не отказываться
          </Button>
          <Button variant="danger" loading={decline.isPending} loadingLabel="Отказываемся" onClick={submit}>
            Отказаться
          </Button>
        </>
      }
    >
      {decline.isError && <FormAlert>{describeError(decline.error)}</FormAlert>}
      <TextArea
        label="Причина для заказчика"
        rows={3}
        maxLength={300}
        value={reason}
        error={fieldError ?? undefined}
        onChange={(event) => setReason(event.target.value)}
      />
    </Modal>
  );
}

function PublishForm({ order }: { order: Order }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const [url, setUrl] = useState('');
  const publish = useMutation({
    mutationFn: () => ordersApi.publish(order.id, url.trim()),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Ссылка отправлена заказчику на проверку.', 'success');
    },
  });

  const error = publish.error instanceof ApiError ? (publish.error.fieldErrors['url']?.[0] ?? null) : null;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    publish.mutate();
  };

  return (
    <Step title="Сегодня день выхода">
      <p>Опубликуйте пост по задаче ниже и пришлите ссылку на него. У заказчика будет 3 дня на проверку, потом оплата придёт сама.</p>
      {publish.isError && !error && <FormAlert>{describeError(publish.error)}</FormAlert>}
      <form className="order__publish" onSubmit={submit} noValidate>
        <TextField
          label="Ссылка на пост"
          type="url"
          inputMode="url"
          placeholder={order.platform === 'telegram' ? 'https://t.me/канал/123' : 'https://…'}
          value={url}
          error={error ?? undefined}
          onChange={(event) => setUrl(event.target.value)}
        />
        <Button type="submit" loading={publish.isPending} loadingLabel="Отправляем">
          Отправить на проверку
        </Button>
      </form>
    </Step>
  );
}

function ConfirmStep({ order }: { order: Order }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const confirm = useMutation({
    mutationFn: () => ordersApi.confirm(order.id),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Заказ закрыт, блогер получил оплату.', 'success');
    },
  });

  return (
    <Step title="Пост вышел — проверьте">
      <p>
        Откройте публикацию и сверьте с задачей. Подтвердите, и блогер получит оплату. Если ничего не сделать, оплата уйдёт
        автоматически {order.autoCompleteAt ? formatMoment(order.autoCompleteAt) : 'через 3 дня'}.
      </p>
      {confirm.isError && <FormAlert>{describeError(confirm.error)}</FormAlert>}
      <div className="order__actions">
        <Button loading={confirm.isPending} loadingLabel="Подтверждаем" onClick={() => confirm.mutate()}>
          Подтвердить пост
        </Button>
      </div>
    </Step>
  );
}

function CancelButton({ order, label }: { order: Order; label: string }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const [open, setOpen] = useState(false);
  const cancel = useMutation({
    mutationFn: () => ordersApi.cancel(order.id, null),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Заказ отменён, деньги вернулись на баланс.', 'success');
      setOpen(false);
    },
  });

  return (
    <>
      <div className="order__actions">
        <Button variant="secondary" onClick={() => setOpen(true)}>
          {label}
        </Button>
      </div>
      <Modal
        open={open}
        title="Отменить заказ?"
        onClose={() => setOpen(false)}
        actions={
          <>
            <Button variant="secondary" onClick={() => setOpen(false)}>
              Не отменять
            </Button>
            <Button variant="danger" loading={cancel.isPending} loadingLabel="Отменяем" onClick={() => cancel.mutate()}>
              Отменить заказ
            </Button>
          </>
        }
      >
        {cancel.isError && <FormAlert>{describeError(cancel.error)}</FormAlert>}
        <p>{formatMoney(order.price)} вернутся на ваш баланс сразу.</p>
      </Modal>
    </>
  );
}
