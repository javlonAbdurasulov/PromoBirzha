import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState, type ReactNode } from 'react';
import { Link, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { offerKeys, offersApi, storeOffer } from '@/features/offers/offersApi';
import { bloggerName, kindLabel, offerDay, offerStatus } from '@/features/offers/offerText';
import { pitchesApi, pitchKeys } from '@/features/offers/pitchesApi';
import { formatPhone } from '@/features/orders/orderText';
import { TrustLine } from '@/features/reviews/TrustLine';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { Offer } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, Card, EmptyState, ErrorState, FormAlert, Modal, Skeleton, TextArea, useBackState, useToast } from '@/shared/ui';
import { OfferChat } from './OfferChat';
import { PitchDialog } from './PitchDialog';
import '../orders/orders.css';
import '../tasks/tasks.css';

/** Одно предложение: условия, ответ блогера, потом телефоны и переписка (ADR 0039). */
export function OfferPage() {
  const { offerId = '' } = useParams();
  const queryClient = useQueryClient();
  const back = useBackState('Предложение');
  const offer = useQuery({
    queryKey: offerKeys.one(offerId),
    queryFn: () => offersApi.get(offerId),
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 2,
  });

  // Открыли — значит, прочитали: и само предложение, и новые сообщения.
  const fresh = offer.data ? offer.data.isNew || (toNumber(offer.data.unread) ?? 0) > 0 : false;
  useEffect(() => {
    if (!fresh) return;
    void offersApi
      .markRead(offerId)
      .then(() => Promise.all([queryClient.invalidateQueries({ queryKey: offerKeys.one(offerId) }), queryClient.invalidateQueries({ queryKey: offerKeys.list })]))
      .catch(() => undefined);
  }, [fresh, offerId, queryClient]);

  if (offer.isPending) {
    return (
      <div className="page order" aria-busy="true">
        <Skeleton height={60} />
        <Skeleton height={240} />
      </div>
    );
  }

  if (offer.isError) {
    return (
      <div className="page order">
        <BackLink to="/offers" label="Предложения" />
        {offer.error instanceof ApiError && offer.error.status === 404 ? (
          <EmptyState title="Предложение не найдено" description="Компания его забрала или ссылка открыта в другом аккаунте." />
        ) : (
          <ErrorState
            error={offer.error instanceof ApiError ? offer.error : new ApiError('unexpected', 'Не удалось загрузить предложение.')}
            onRetry={() => void offer.refetch()}
          />
        )}
      </div>
    );
  }

  const data = offer.data;
  const status = offerStatus(data);
  const blogger = data.viewerSide === 'blogger';
  const phone = blogger ? data.company.phone : data.blogger.phone;
  return (
    <div className="page order">
      <BackLink to="/offers" label="Предложения" />
      <header className="order__head">
        <h1 className="page__title task__title">{data.title}</h1>
        <span className={`order-status order-status--${status.tone}`}>{status.label}</span>
      </header>
      <div className="order__layout">
        <div className="order__main">
          <Card className="order__section" aria-labelledby="offer-text">
            <h2 id="offer-text">{kindLabel(data.kind)}</h2>
            <p className="order__brief task__brief">{data.text}</p>
          </Card>
          <OfferStep offer={data} />
          {(data.state === 'interested' || data.state === 'closed') && <OfferChat offer={data} />}
        </div>
        <Card className="order__terms" aria-label="Условия">
          {blogger ? (
            <Term label="Компания">
              <Link to={`/companies/${data.company.profileId}`} state={back}>
                {data.company.name}
              </Link>
              <span className="order__muted">
                <br />
                {data.company.industry}
                {data.company.city && `, ${data.company.city}`}
                <br />
                <TrustLine trust={data.company.trust} newcomer="Новая на платформе" />
              </span>
            </Term>
          ) : (
            <Term label="Блогер">
              <Link to={`/bloggers/${data.blogger.profileId}`} state={back}>
                {bloggerName(data)}
              </Link>
              <span className="order__muted">
                <br />
                {data.blogger.niche}
              </span>
            </Term>
          )}
          {data.state === 'interested' && (
            <Term label="Телефон">
              {phone ? <a href={`tel:${phone}`}>{formatPhone(phone)}</a> : <span className="order__muted">Не указан — напишите в переписке</span>}
            </Term>
          )}
          <Term label="Бюджет">{data.budget ? formatMoney(data.budget) : blogger ? 'Не указан — назовите свою цену' : 'Не указан — цену назовёт блогер'}</Term>
          <Term label="Отправлено">{offerDay(data.createdAt)}</Term>
          {data.state === 'sent' && <Term label="Ответить до">{offerDay(data.respondBy)}</Term>}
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

/** Что сейчас можно сделать — или чем закончилось. */
function OfferStep({ offer }: { offer: Offer }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [asking, setAsking] = useState<'decline' | 'withdraw' | 'close' | null>(null);
  const [reason, setReason] = useState('');
  const [pitching, setPitching] = useState(false);
  const blogger = offer.viewerSide === 'blogger';

  // Цена уже названа: ведём к торгу. Закрылся без заказа — можно назвать новую.
  const pitchId = offer.pitchId ?? '';
  const pitch = useQuery({ queryKey: pitchKeys.one(pitchId), queryFn: () => pitchesApi.get(pitchId), enabled: Boolean(pitchId) });
  const settled = pitch.data?.state === 'open' || pitch.data?.state === 'accepted';
  const dialogPitch = pitching && <PitchDialog offer={offer} companyProfileId={offer.company.profileId} companyName={offer.company.name} onClose={() => setPitching(false)} />;

  const act = useMutation({
    mutationFn: (action: 'interested' | 'decline' | 'withdraw' | 'close') =>
      action === 'decline' ? offersApi.decline(offer.id, reason.trim() || null) : offersApi[action](offer.id),
    onSuccess: (next, action) => {
      setAsking(null);
      storeOffer(queryClient, next);
      if (action === 'interested') toast.show('Компания узнает, что вам интересно. Можно писать и звонить.', 'success');
    },
  });
  const error = act.error ? <FormAlert>{describeError(act.error)}</FormAlert> : null;
  const cancel = () => {
    act.reset();
    setAsking(null);
  };
  const dialog = (title: string, text: string, confirm: string, action: 'decline' | 'withdraw' | 'close', field?: ReactNode) => (
    <Modal
      open
      title={title}
      onClose={cancel}
      actions={
        <>
          <Button variant="secondary" onClick={cancel}>
            Не сейчас
          </Button>
          <Button loading={act.isPending} loadingLabel="Сохраняем" onClick={() => act.mutate(action)}>
            {confirm}
          </Button>
        </>
      }
    >
      <p>{text}</p>
      {field}
      {error}
    </Modal>
  );

  if (offer.state === 'sent') {
    return blogger ? (
      <Card className="order__step">
        <h2>Вам интересно?</h2>
        <p>Назовите свою цену — компания согласится, предложит другую или откажется. Нужны подробности — нажмите «Интересно»: это ни к чему не обязывает, вы увидите телефоны друг друга и сможете переписываться.</p>
        {!asking && error}
        <div className="order__actions">
          <Button onClick={() => setPitching(true)}>Назвать свою цену</Button>
          <Button variant="secondary" loading={act.isPending && !asking} loadingLabel="Отвечаем" onClick={() => act.mutate('interested')}>
            Интересно
          </Button>
          <Button variant="ghost" onClick={() => setAsking('decline')}>
            Отклонить
          </Button>
        </div>
        {dialogPitch}
        {asking === 'decline' &&
          dialog(
            'Отклонить предложение?',
            'Компания получит ответ и сможет написать вам снова не раньше чем через 30 дней после этого предложения.',
            'Отклонить',
            'decline',
            <TextArea label="Причина" hint="Необязательно, её увидит компания" rows={2} maxLength={300} value={reason} onChange={(event) => setReason(event.target.value)} />,
          )}
      </Card>
    ) : (
      <Card className="order__step">
        <h2>Ждём ответа блогера</h2>
        <p>Он может ответить до {offerDay(offer.respondBy)}. Мы сразу вам напишем.</p>
        <div>
          <Button variant="secondary" onClick={() => setAsking('withdraw')}>
            Забрать предложение
          </Button>
        </div>
        {asking === 'withdraw' &&
          dialog('Забрать предложение?', 'Блогер больше его не увидит. Написать этому блогеру снова можно через 30 дней после отправки.', 'Забрать', 'withdraw')}
      </Card>
    );
  }

  if (offer.state === 'interested') {
    return (
      <Card className="order__step">
        <h2>{blogger ? 'Обсудите условия' : 'Блогеру интересно'}</h2>
        <p>
          {pitchId
            ? 'Цена уже названа, условия и ответы — на её странице. '
            : blogger
              ? 'Назовите свою цену, день можно выбрать позже. Компания согласится — появится заказ. '
              : 'Обсудите, что и когда нужно сделать, — блогер пришлёт цену. '}
          Не переводите деньги заранее: вне заказа ПромоБиржа не сможет их вернуть.
        </p>
        <div className="order__actions">
          {pitchId && (
            <Link className="btn btn--primary" to={`/pitches/${pitchId}`}>
              <span className="btn__label">{blogger ? 'Открыть вашу цену' : 'Посмотреть цену блогера'}</span>
            </Link>
          )}
          {blogger && !(pitchId && (settled || pitch.isPending)) && (
            <Button variant={pitchId ? 'secondary' : 'primary'} onClick={() => setPitching(true)}>
              {pitchId ? 'Назвать новую цену' : 'Назвать свою цену'}
            </Button>
          )}
          <Button variant="secondary" onClick={() => setAsking('close')}>
            Завершить разговор
          </Button>
        </div>
        {dialogPitch}
        {asking === 'close' && dialog('Завершить разговор?', 'Телефоны скроются, писать будет нельзя. Переписка останется.', 'Завершить', 'close')}
      </Card>
    );
  }

  const text = {
    declined: blogger ? 'Вы отклонили предложение.' : 'Блогеру это предложение не подошло.',
    withdrawn: 'Вы забрали предложение, блогер его не видит.',
    closed: 'Разговор завершён, писать больше нельзя.',
    expired: blogger ? 'Срок ответа вышел.' : 'Блогер не ответил вовремя.',
  }[offer.state];
  return (
    <Card className="order__step order__step--closed">
      <h2>Предложение закрыто</h2>
      <p>{text}</p>
      {offer.declineReason && <p>Причина: {offer.declineReason}</p>}
    </Card>
  );
}
