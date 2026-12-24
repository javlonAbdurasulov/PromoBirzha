import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { X } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { Attachments } from '@/features/files/Attachments';
import { DropZone } from '@/features/files/DropZone';
import { MAX_REPORT_FILES } from '@/features/files/filePolicy';
import { UploadList } from '@/features/files/UploadList';
import { useUploads } from '@/features/files/useUploads';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { PERIOD_LABEL, sourceText, viewsText, waitingText } from '@/features/orders/reportText';
import { ApiError } from '@/shared/api/problem';
import type { AccountRole, AdReportPeriod, Order } from '@/shared/api/types';
import { formatMoment } from '@/features/orders/orderText';
import { Button, Card, ErrorState, FormAlert, Skeleton, TextField, useBackState, useToast } from '@/shared/ui';
import './report.css';

/** Сколько просмотров набрала реклама (ADR 0038): блогер вписывает, заказчик видит цифру, её источник и скриншот. */
export function AdReportCard({ order, role }: { order: Order; role: AccountRole }) {
  const back = useBackState('Заказ');
  const blogger = role === 'blogger';
  const report = useQuery({ queryKey: orderKeys.report(order.id), queryFn: () => ordersApi.report(order.id) });
  const periods = report.data?.periods ?? [];

  return (
    <Card className="order__section" aria-labelledby="report-title">
      <h2 id="report-title">Просмотры</h2>
      {report.isPending && <Skeleton height={96} />}
      {report.isError && (
        <ErrorState
          error={report.error instanceof ApiError ? report.error : new ApiError('unexpected', 'Не удалось загрузить просмотры.')}
          onRetry={() => void report.refetch()}
        />
      )}
      {periods.map((period) => (
        <PeriodBlock key={period.period} orderId={order.id} period={period} blogger={blogger} />
      ))}
      {periods.length > 0 && (
        <p className="order__muted">
          {blogger ? 'Цифры увидит заказчик, в ваш профиль они не попадут. На оплату не влияют.' : 'Цифры называет блогер, платформа их не проверяет. Оплата от них не зависит.'}
        </p>
      )}
      {periods.some((period) => period.state === 'submitted') && (
        <div>
          <Link className="btn btn--secondary" to={`/orders/${order.id}/report`} state={back}>
            <span className="btn__label">Открыть отчёт</span>
          </Link>
        </div>
      )}
    </Card>
  );
}

function PeriodBlock({ orderId, period, blogger }: { orderId: string; period: AdReportPeriod; blogger: boolean }) {
  const [editing, setEditing] = useState(false);
  const views = viewsText(period);
  const form = period.canSubmit && (period.state === 'open' || editing);

  return (
    <section className="report-period" aria-label={PERIOD_LABEL[period.period]}>
      <h3 className="report-period__label">{PERIOD_LABEL[period.period]}</h3>
      {form ? (
        <ReportForm orderId={orderId} period={period} onDone={() => setEditing(false)} />
      ) : views ? (
        <>
          <p className="report-period__views">{views}</p>
          <p className="order__muted">{sourceText(period)}</p>
          <Attachments files={period.screenshots} />
          {period.canSubmit && (
            <div>
              <Button variant="secondary" onClick={() => setEditing(true)}>
                Исправить
              </Button>
            </div>
          )}
        </>
      ) : (
        <p className="report-period__waiting">{waitingText(period, blogger)}</p>
      )}
    </section>
  );
}

function ReportForm({ orderId, period, onDone }: { orderId: string; period: AdReportPeriod; onDone: () => void }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [views, setViews] = useState(period.views === null ? '' : String(period.views));
  const [viewsError, setViewsError] = useState<string | undefined>();
  const [filesError, setFilesError] = useState<string | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  // При исправлении прежние скриншоты остаются, пока их не убрали.
  const [kept, setKept] = useState(period.screenshots);
  const uploads = useUploads('reportProof', { max: MAX_REPORT_FILES - kept.length, onInvalid: setFilesError });
  const correcting = period.state === 'submitted';

  const submit = useMutation({
    mutationFn: (value: number) => ordersApi.submitReport(orderId, period.period, value, [...kept.map((file) => file.id), ...uploads.readyIds]),
    onSuccess: (report) => {
      queryClient.setQueryData(orderKeys.report(orderId), report);
      toast.show(correcting ? 'Исправили.' : 'Отправили заказчику.', 'success');
      onDone();
    },
    onError: (error) => {
      const field = error instanceof ApiError ? error.fieldErrors['views']?.[0] : undefined;
      if (field) setViewsError(field);
      else setFormError(describeError(error));
    },
  });

  const onSubmit = (event: FormEvent) => {
    event.preventDefault();
    setFormError(null);
    // «12 480» с пробелами копируют прямо со счётчика.
    const digits = views.replace(/\s/g, '');
    const value = Number(digits);
    if (!/^\d+$/.test(digits) || value < 1 || value > 1_000_000_000) {
      setViewsError('Впишите число со счётчика, например 12480.');
      return;
    }
    if (uploads.busy || uploads.blocked) {
      setFilesError(uploads.busy ? 'Дождитесь, пока скриншоты загрузятся и пройдут проверку.' : 'Уберите скриншоты, которые не загрузились, или загрузите их заново.');
      return;
    }
    setViewsError(undefined);
    setFilesError(null);
    submit.mutate(value);
  };

  return (
    <form className="report-form" onSubmit={onSubmit} noValidate>
      {formError && <FormAlert>{formError}</FormAlert>}
      <TextField
        label="Сколько просмотров сейчас"
        hint={correcting ? 'Исправить можно в течение суток после отправки' : `Число со счётчика публикации. Прислать можно до ${formatMoment(period.closesAt)}`}
        inputMode="numeric"
        autoComplete="off"
        value={views}
        onChange={(event) => setViews(event.currentTarget.value)}
        error={viewsError}
      />
      {kept.length > 0 && (
        <ul className="report-form__kept" aria-label="Прикреплённые скриншоты">
          {kept.map((file) => (
            <li key={file.id}>
              <span>{file.fileName}</span>
              <button type="button" className="report-form__remove" aria-label={`Убрать ${file.fileName}`} onClick={() => setKept((list) => list.filter((item) => item.id !== file.id))}>
                <X size={18} strokeWidth={1.75} aria-hidden="true" />
              </button>
            </li>
          ))}
        </ul>
      )}
      <DropZone
        purpose="reportProof"
        label="Выбрать скриншот"
        onFiles={(files) => {
          setFilesError(null);
          uploads.add(files);
        }}
      >
        <p className="report-form__label">Скриншот счётчика — необязательно, но с ним заказчику спокойнее. До {MAX_REPORT_FILES} файлов</p>
      </DropZone>
      {filesError && (
        <p className="field__error" role="alert">
          {filesError}
        </p>
      )}
      <UploadList uploads={uploads} label="Скриншоты" />
      <div className="order__actions">
        <Button type="submit" loading={submit.isPending} loadingLabel="Отправляем">
          {correcting ? 'Сохранить' : 'Отправить'}
        </Button>
        {correcting && (
          <Button variant="secondary" onClick={onDone}>
            Отмена
          </Button>
        )}
      </div>
    </form>
  );
}
