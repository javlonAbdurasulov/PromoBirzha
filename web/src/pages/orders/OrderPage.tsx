import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ExternalLink, Megaphone } from 'lucide-react';
import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { hasAcceptedAddons, hasOpenAddons } from '@/features/orders/addons';
import { nextStep } from '@/features/orders/orderNext';
import { formatMoment, formatPhone, onlinePart, sideOf, STATUS_LABEL } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { portfolioApi, portfolioKeys } from '@/features/profile/portfolioApi';
import { keepText } from '@/features/profile/stats';
import { repeatLink } from '@/features/saved/savedApi';
import { TrustLine } from '@/features/reviews/TrustLine';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AccountRole, Order } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatOnDate, formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';
import { useNow } from '@/shared/lib/useNow';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, Card, EmptyState, ErrorState, FormAlert, Modal, Skeleton, TextArea, TextField, useBackState, useToast } from '@/shared/ui';
import { AddonsCard } from './AddonsCard';
import { AdReportCard } from './AdReportCard';
import { OrderChat } from './OrderChat';
import { ReviewCard } from './ReviewCard';
import './orders.css';

const HOURS = { one: 'час', few: 'часа', many: 'часов' };

/** Один заказ: условия, что сейчас происходит и что можно сделать именно вам. */
export function OrderPage() {
  const back = useBackState('Заказ');
  const { orderId = '' } = useParams();
  const session = useSession();
  const accountRole = session.status === 'authenticated' ? session.user.role : 'company';
  const order = useQuery({ queryKey: orderKeys.one(orderId), queryFn: () => ordersApi.get(orderId) });
  const now = useNow();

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
        <BackLink to="/orders" label="Заказы" />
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
  const role = sideOf(data, accountRole);
  return (
    <div className="page order">
      <BackLink to="/orders" label="Заказы" />
      <header className="order__head">
        <h1 className="page__title">
          {formatLabel(data.platform, data.format)} {formatOnDate(data.publishOn)}
        </h1>
        <StatusPill order={data} role={role} now={now} />
      </header>

      <div className="order__layout">
        <div className="order__main">
          <NextStep order={data} role={role} />
          <Card className="order__section" aria-labelledby="brief-title">
            <h2 id="brief-title">{data.pitchId ? 'О чём договорились' : 'Задача от заказчика'}</h2>
            {data.topic && (
              <p className="order__topic">
                <span className="order__muted">Что рекламируют: </span>
                <strong>{data.topic}</strong>
              </p>
            )}
            <p className="order__brief">{data.brief}</p>
            {data.taskId && (
              <p className="order__muted">
                Заказ из задания, цену назвал блогер. <Link to={`/tasks/${data.taskId}`} state={back}>Открыть задание</Link>
              </p>
            )}
            {data.pitchId && (
              <p className="order__muted">
                Рекламу предложил блогер, цену и день вы согласовали. <Link to={`/pitches/${data.pitchId}`} state={back}>Открыть предложение</Link>
              </p>
            )}
            <AdMarking role={role} companyName={data.companyName} />
          </Card>
          <AddonsCard order={data} role={role} />
          {data.disputeReason && data.status !== 'disputed' && <DisputeOutcome order={data} />}
          {data.publicationUrl && (
            <Card className="order__section">
              <h2>Публикация</h2>
              <a className="order__link" href={data.publicationUrl} target="_blank" rel="noopener noreferrer">
                {data.publicationUrl}
                <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
                <span className="visually-hidden"> (откроется в новой вкладке)</span>
              </a>
              {role === 'blogger' && data.status === 'completed' && <AddToWorks orderId={data.id} />}
            </Card>
          )}
          {data.publicationUrl && <AdReportCard order={data} role={role} />}
          {(data.canReview || data.reviewedByMe) && <ReviewCard order={data} role={role} />}
          <OrderChat order={data} viewer={role === 'blogger' ? 'blogger' : 'company'} />
        </div>

        <Card className="order__terms" aria-label="Условия">
          <Term label={role === 'blogger' ? 'Заказчик' : 'Блогер'}>
            {role === 'blogger' ? (
              <span className="order__party">
                {data.companyLogoUrl && <img className="order__logo" src={data.companyLogoUrl} alt="" width={28} height={28} />}
                {data.customerIsBlogger ? (
                  <Link to={`/bloggers/${data.companyProfileId}`} state={back}>{data.companyName}</Link>
                ) : (
                  <CompanyName order={data} />
                )}
              </span>
            ) : (
              <Link to={`/bloggers/${data.bloggerProfileId}`} state={back}>@{data.handle}</Link>
            )}
          </Term>
          {role === 'blogger' && data.companyPhone && (
            <Term label="Телефон заказчика">
              <a href={`tel:${data.companyPhone}`}>{formatPhone(data.companyPhone)}</a>
            </Term>
          )}
          <Term label="Площадка">
            <a href={data.channelUrl} target="_blank" rel="noopener noreferrer">
              {role === 'blogger' ? `${PLATFORM_LABEL[data.platform]} @${data.handle}` : `Открыть в ${PLATFORM_LABEL[data.platform]}`}
            </a>
          </Term>
          <Term label="День выхода">{formatWeekdayDayMonth(data.publishOn)}</Term>
          <Term label="Условия">{terms(data)}</Term>
          <Term label="Цена">
            {formatMoney(data.price)}
            {hasAcceptedAddons(data) && <span className="order__muted"> — вместе с допами</span>}
          </Term>
          {data.cashPart && (
            <>
              <Term label="Через сайт">
                {formatMoney(onlinePart(data))}
                <span className="order__muted"> — под защитой платформы</span>
              </Term>
              <Term label="Наличными">
                {formatMoney(data.cashPart)}
                <span className="order__muted">
                  {role === 'blogger' ? ' — получаете от заказчика сами' : ' — передаёте блогеру сами'}, платформа эту часть не гарантирует
                </span>
              </Term>
            </>
          )}
          {role === 'blogger' && (
            <Term label="Вам на баланс">
              {formatMoney(data.bloggerPayout)}
              {data.platformFee && <span className="order__muted"> — после сбора платформы {formatMoney(data.platformFee)}</span>}
            </Term>
          )}
        </Card>
      </div>
    </div>
  );
}

/** Что сейчас — словами того, кто смотрит: «Ответьте на заявку» блогеру и «Ждём ответа блогера» заказчику. */
function StatusPill({ order, role, now }: { order: Order; role: AccountRole; now: Date }) {
  const step = nextStep(order, role, now);
  const tone = step.urgent ? 'urgent' : step.turn === 'closed' && order.status === 'completed' ? 'done' : step.turn;
  return (
    <span className="order__status">
      <span className={`order-status order-status--${tone}`}>{step.label}</span>
      {step.when && <span className="order__status-when">{step.when}</span>}
    </span>
  );
}

/**
 * Кто заказчик: название ведёт на страницу компании, под ним — оценка блогеров и число сделок, чтобы решить,
 * не уходя с заказа. Аккаунт компании удалён или страница не загрузилась — остаётся просто название.
 */
function CompanyName({ order }: { order: Order }) {
  const back = useBackState('Заказ');
  const company = useQuery({
    queryKey: profileKeys.publicCompany(order.companyProfileId),
    queryFn: () => profileApi.publicCompany(order.companyProfileId),
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 2,
  });
  if (!company.data) return order.companyName;
  return (
    <span className="order__company">
      <Link to={`/companies/${order.companyProfileId}`} state={back}>{order.companyName}</Link>
      <TrustLine trust={company.data.trust} newcomer="Новая на платформе" />
    </span>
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
  if (keep !== null) parts.push(keepText(keep));
  return parts.length > 0 ? parts.join(', ') : 'без особых условий';
}

/** Что сейчас происходит и какое действие — ваше. Одно главное действие на экран. */
function NextStep({ order, role }: { order: Order; role: AccountRole }) {
  const today = todayInTashkent();

  switch (order.status) {
    case 'awaitingBlogger':
      if (role === 'blogger') return <BloggerAnswer order={order} />;
      return order.paymentDue ? (
        <Step title="Заявка у блогера">
          <p>
            Блогер посмотрит тематику и задачу и ответит до {formatMoment(order.respondBy)}. Деньги пока не списаны: когда блогер
            примет заявку, {formatMoney(onlinePart(order))} заморозятся на балансе до выхода поста.
          </p>
          <CancelButton order={order} label="Отменить заявку" />
        </Step>
      ) : (
        <Step title="Ждём ответа блогера">
          <p>
            {formatMoney(onlinePart(order))} заморожены на платформе. Если блогер не ответит до {formatMoment(order.respondBy)}, деньги
            вернутся на баланс.
          </p>
          <CancelButton order={order} label="Отменить заказ" />
        </Step>
      );
    case 'awaitingPayment':
      return role === 'company' ? (
        <PayStep order={order} />
      ) : (
        <Step title="Ждём оплату заказчика">
          <p>
            Вы приняли заявку, но у заказчика не хватило денег на балансе. Он может оплатить до{' '}
            {order.payBy ? formatMoment(order.payBy) : 'конца срока'}. День пока свободен: если раньше оплатят другую заявку на этот
            день, она его займёт, а эта закроется.
          </p>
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
    case 'disputed':
      return role === 'company' ? (
        <Step title="Спор у модератора">
          <p>
            {formatMoney(onlinePart(order))} заморожены, пока модератор не решит. Он посмотрит пост и переписку и либо оплатит работу
            блогеру, либо вернёт деньги вам. Ответить модератору можно в переписке ниже.
          </p>
          <Quote label="Ваша причина">{order.disputeReason}</Quote>
        </Step>
      ) : (
        <Step title="Заказчик не согласен с постом">
          <p>
            Оплата заморожена до решения модератора. Объясните в переписке, как пост соответствует задаче: модератор прочитает её
            и решит, кому уйдут деньги.
          </p>
          <Quote label="Причина заказчика">{order.disputeReason}</Quote>
        </Step>
      );
    case 'refunded':
      return (
        <Step title="Деньги возвращены по спору" tone="closed">
          <p>{role === 'company' ? `${formatMoney(onlinePart(order))} вернулись на ваш баланс.` : 'Модератор вернул деньги заказчику.'}</p>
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
          {role === 'blogger' ? <Link to="/wallet">К балансу</Link> : <RepeatLink order={order} />}
        </Step>
      );
    default:
      return (
        <Step title={STATUS_LABEL[order.status]} tone="closed">
          {order.closeReason && <p>Причина: {order.closeReason}</p>}
          <p>{order.paymentDue ? 'Деньги не списывались.' : role === 'company' ? `${formatMoney(onlinePart(order))} вернулись на ваш баланс.` : 'Деньги вернулись заказчику.'}</p>
          {role === 'company' && (order.status === 'expired' || order.status === 'cancelled') && <RepeatLink order={order} />}
        </Step>
      );
  }
}

/** Та же задача ещё раз: заявка откроется заполненной, останется выбрать день (ADR 0037). */
function RepeatLink({ order }: { order: Order }) {
  const back = useBackState('Заказ');
  return (
    <div>
      <Link className="btn btn--secondary" to={repeatLink(order.bloggerProfileId, order.id)} state={back}>
        <span className="btn__label">Повторить заказ</span>
      </Link>
    </div>
  );
}

function Quote({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="order__quote">
      <span className="term__label">{label}</span>
      <p>{children}</p>
    </div>
  );
}

/** Чем закончился спор: причина заказчика и решение модератора — обеим сторонам. */
function DisputeOutcome({ order }: { order: Order }) {
  return (
    <Card className="order__section" aria-label="Спор">
      <h2>Спор</h2>
      <Quote label="Причина заказчика">{order.disputeReason}</Quote>
      {order.resolution && (
        <Quote label={order.status === 'refunded' ? 'Решение модератора: деньги заказчику' : 'Решение модератора: оплата блогеру'}>
          {order.resolution}
        </Quote>
      )}
    </Card>
  );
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
      toast.show(
        next.status === 'awaitingPayment'
          ? 'Заявка принята. Ждём оплату заказчика — день займётся, когда он оплатит.'
          : 'Заказ ваш. Деньги заказчика заморожены, день выхода снят со свободных.',
        'success',
      );
    },
  });

  return (
    <Step title="Новая заявка — ответьте">
      <p>
        Посмотрите тематику и задачу ниже, телефон заказчика — в условиях. Подходит — примите: {formatMoney(onlinePart(order))} заказчика заморозятся на платформе и придут к вам
        после выхода поста. Не подходит тематика — откажитесь и коротко объясните почему. Ответьте до {formatMoment(order.respondBy)},
        иначе заявка закроется.
      </p>
      {accept.isError && <FormAlert>{describeError(accept.error)}</FormAlert>}
      <div className="order__actions">
        <Button loading={accept.isPending} loadingLabel="Принимаем" onClick={() => accept.mutate()}>
          Принять заявку
        </Button>
        <Button variant="secondary" onClick={() => setDeclining(true)}>
          Отказаться
        </Button>
      </div>
      {declining && <DeclineDialog order={order} onClose={() => setDeclining(false)} />}
    </Step>
  );
}

/** Блогер принял, а денег не хватило: пополнить и оплатить до срока. */
function PayStep({ order }: { order: Order }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const wallet = useQuery({ queryKey: walletKeys.wallet, queryFn: paymentsApi.wallet });
  const pay = useMutation({
    mutationFn: () => ordersApi.pay(order.id),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Оплачено. Деньги заморожены до выхода поста, день ваш.', 'success');
    },
  });
  const amount = onlinePart(order);
  const notEnough = wallet.data ? BigInt(wallet.data.available.amount) < BigInt(amount.amount) : false;

  return (
    <Step title="Блогер принял заявку — оплатите">
      <p>
        Оплатите {formatMoney(amount)} до {order.payBy ? formatMoment(order.payBy) : 'конца срока'}: деньги заморозятся до выхода
        поста, а день выхода закрепится за вами. Пока заявка не оплачена, день может занять другой заказчик.
      </p>
      {notEnough && wallet.data && (
        <FormAlert>
          <span>
            На балансе {formatMoney(wallet.data.available)} — не хватает. <Link to="/wallet">Пополнить баланс</Link>
          </span>
        </FormAlert>
      )}
      {pay.isError && <FormAlert>{describeError(pay.error)}</FormAlert>}
      <div className="order__actions">
        <Button loading={pay.isPending} loadingLabel="Оплачиваем" disabled={notEnough} onClick={() => pay.mutate()}>
          Оплатить {formatMoney(amount)}
        </Button>
      </div>
      <CancelButton order={order} label="Отменить заявку" />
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
      toast.show(next.paymentDue ? 'Вы отказались. Заказчик получит вашу причину.' : 'Вы отказались. Деньги вернулись заказчику.', 'success');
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
      title="Отказаться от заявки?"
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
      {hasOpenAddons(order) && <p>В заказе есть доп без ответа: после отправки ссылки он закроется.</p>}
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
  const [disputing, setDisputing] = useState(false);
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
        автоматически {order.autoCompleteAt ? formatMoment(order.autoCompleteAt) : 'через 3 дня'}. Пост не по задаче — откройте
        спор до этого срока.
      </p>
      {confirm.isError && <FormAlert>{describeError(confirm.error)}</FormAlert>}
      <div className="order__actions">
        <Button loading={confirm.isPending} loadingLabel="Подтверждаем" onClick={() => confirm.mutate()}>
          Подтвердить пост
        </Button>
        <Button variant="secondary" onClick={() => setDisputing(true)}>
          Не согласна с постом
        </Button>
      </div>
      {disputing && <DisputeDialog order={order} onClose={() => setDisputing(false)} />}
    </Step>
  );
}

const DISPUTE_MIN = 10;
const DISPUTE_MAX = 900;

function DisputeDialog({ order, onClose }: { order: Order; onClose: () => void }) {
  const toast = useToast();
  const updated = useOrderUpdate();
  const [reason, setReason] = useState('');
  const [fieldError, setFieldError] = useState<string | null>(null);
  const dispute = useMutation({
    mutationFn: () => ordersApi.dispute(order.id, reason.trim()),
    onSuccess: async (next) => {
      await updated(next);
      toast.show('Спор открыт. Модератор ответит в переписке заказа.', 'success');
      onClose();
    },
  });

  const serverField = dispute.error instanceof ApiError ? (dispute.error.fieldErrors['reason']?.[0] ?? null) : null;

  const submit = () => {
    if (reason.trim().length < DISPUTE_MIN) {
      setFieldError('Опишите, что не так с постом: от 10 символов. Модератор будет решать по этому описанию и переписке.');
      return;
    }
    setFieldError(null);
    dispute.mutate();
  };

  return (
    <Modal
      open
      title="Открыть спор по посту?"
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Не открывать
          </Button>
          <Button variant="danger" loading={dispute.isPending} loadingLabel="Открываем спор" onClick={submit}>
            Открыть спор
          </Button>
        </>
      }
    >
      <p>
        Автоматическая оплата остановится, {formatMoney(onlinePart(order))} останутся замороженными. Модератор посмотрит пост и
        переписку и решит: оплатить работу блогеру или вернуть деньги вам. Решение окончательное.
      </p>
      {dispute.isError && !serverField && <FormAlert>{describeError(dispute.error)}</FormAlert>}
      <TextArea
        label="Что не так с постом"
        rows={4}
        maxLength={DISPUTE_MAX}
        value={reason}
        hint="Например: пост удалили раньше срока, нет ссылки на сайт, не тот продукт."
        error={fieldError ?? serverField ?? undefined}
        onChange={(event) => setReason(event.target.value)}
      />
    </Modal>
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
      toast.show(next.paymentDue ? 'Заявка отменена.' : 'Заказ отменён, деньги вернулись на баланс.', 'success');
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
        title={order.paymentDue ? 'Отменить заявку?' : 'Отменить заказ?'}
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
        <p>{order.paymentDue ? 'Деньги не списывались — блогер увидит, что заявка отменена.' : `${formatMoney(onlinePart(order))} вернутся на ваш баланс сразу.`}</p>
      </Modal>
    </>
  );
}

/** Закон о рекламе: публикация заметно помечается как реклама. Блогеру — что сделать, компании — чего ждать. */
function AdMarking({ role, companyName }: { role: string | null; companyName: string }) {
  return (
    <p className="order__marking">
      <Megaphone size={16} strokeWidth={1.75} aria-hidden="true" />
      {role === 'blogger' ? (
        <span>
          Отметьте публикацию как рекламу: пометка «Реклама» («Reklama») и название заказчика — {companyName}. Этого требует
          закон; без пометки заказчик вправе открыть спор.
        </span>
      ) : (
        <span>Блогер отметит публикацию пометкой «Реклама» и вашим названием — этого требует закон о рекламе.</span>
      )}
    </p>
  );
}

/**
 * Завершённую сделку — в портфолио (ADR 0029): пост приняла компания, поэтому в профиле он отмечен
 * «подтверждено сделкой». Имя заказчика в профиле не показываем.
 */
function AddToWorks({ orderId }: { orderId: string }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [added, setAdded] = useState(false);
  const add = useMutation({
    mutationFn: () => portfolioApi.addDeal({ orderId }),
    onSuccess: () => {
      setAdded(true);
      void queryClient.invalidateQueries({ queryKey: portfolioKeys.own });
      toast.show('Пост добавлен в «Лучшие работы» с отметкой «подтверждено сделкой».', 'success');
    },
    onError: (failure) => {
      if (failure instanceof ApiError && failure.code === 'portfolio.order_already_added') {
        setAdded(true);
        return;
      }
      toast.show(describeError(failure), 'error');
    },
  });

  if (added) {
    return (
      <p className="order__muted">
        Пост в ваших работах. <Link to="/blogger">Посмотреть в профиле</Link>
      </p>
    );
  }

  return (
    <div>
      <Button variant="secondary" onClick={() => add.mutate()} loading={add.isPending} loadingLabel="Добавляем">
        Добавить в мои работы
      </Button>
      <p className="order__muted">Заказчики увидят пост в вашем профиле с отметкой «подтверждено сделкой». Имя заказчика не показываем.</p>
    </div>
  );
}

