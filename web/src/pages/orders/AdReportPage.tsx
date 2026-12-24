import { useQuery } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useParams } from 'react-router';
import { useFileLink } from '@/features/files/useFileLink';
import { formatMoment } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { PERIOD_LABEL, sourceText, viewsText, waitingText } from '@/features/orders/reportText';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { ApiError } from '@/shared/api/problem';
import type { AdReportPeriod, Attachment } from '@/shared/api/types';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, EmptyState, ErrorState, Skeleton } from '@/shared/ui';
import './orders.css';
import './report.css';

/**
 * Отчёт одним листом: показать руководителю или сохранить в PDF. PDF делает сам браузер через печать —
 * так в нём те же шрифты и скриншоты, что на экране, и на сервере не нужна отдельная программа (ADR 0038).
 */
export function AdReportPage() {
  const { orderId = '' } = useParams();
  const order = useQuery({ queryKey: orderKeys.one(orderId), queryFn: () => ordersApi.get(orderId) });
  const report = useQuery({ queryKey: orderKeys.report(orderId), queryFn: () => ordersApi.report(orderId) });
  // Пока скриншоты не загрузились, в PDF на их месте была бы пустота.
  const [settled, setSettled] = useState<string[]>([]);

  const data = order.data;
  const title = data ? `Отчёт по рекламе, @${data.handle}, ${data.publishOn}` : null;
  // Браузер берёт имя PDF-файла из заголовка страницы.
  useEffect(() => {
    if (!title) return;
    const before = document.title;
    document.title = title;
    return () => {
      document.title = before;
    };
  }, [title]);

  if (order.isPending || report.isPending) {
    return (
      <div className="page report">
        <Skeleton height={60} />
        <Skeleton height={320} />
      </div>
    );
  }

  if (order.isError || report.isError) {
    const error = order.error ?? report.error;
    return (
      <div className="page report">
        <BackLink to="/orders" label="Заказы" />
        {error instanceof ApiError && error.status === 404 ? (
          <EmptyState title="Отчёт не найден" description="Заказ создан в другом аккаунте или ссылка с ошибкой." />
        ) : (
          <ErrorState
            error={error instanceof ApiError ? error : new ApiError('unexpected', 'Не удалось загрузить отчёт.')}
            onRetry={() => {
              void order.refetch();
              void report.refetch();
            }}
          />
        )}
      </div>
    );
  }

  const found = order.data;
  const periods = report.data.periods;
  if (periods.length === 0) {
    return (
      <div className="page report">
        <BackLink to={`/orders/${orderId}`} label="Заказ" />
        <EmptyState title="Отчёта пока нет" description="Он появится, когда реклама выйдет." />
      </div>
    );
  }

  const blogger = found.viewerSide === 'blogger';
  const shots = periods.flatMap((period) => period.screenshots);
  const ready = shots.every((file) => settled.includes(file.id));

  return (
    <div className="page report">
      <BackLink to={`/orders/${orderId}`} label="Заказ" />
      <header className="report__head">
        <h1 className="page__title">Отчёт по рекламе</h1>
        <div className="report__actions">
          <Button onClick={() => window.print()} loading={!ready} loadingLabel="Готовим скриншоты">
            Сохранить в PDF
          </Button>
          <p className="order__muted">Откроется окно печати: выберите «Сохранить как PDF».</p>
        </div>
      </header>

      <article className="report__sheet" aria-label="Отчёт">
        <dl className="report__facts">
          <Fact label="Что рекламировали">{found.topic ?? found.brief}</Fact>
          <Fact label="Заказчик">{found.companyName}</Fact>
          <Fact label="Блогер">
            @{found.handle}, {PLATFORM_LABEL[found.platform]}
          </Fact>
          <Fact label="Формат">{formatLabel(found.platform, found.format)}</Fact>
          <Fact label="День выхода">{formatWeekdayDayMonth(found.publishOn)}</Fact>
          <Fact label="Цена размещения">{formatMoney(found.price)}</Fact>
          {found.publicationUrl && (
            <Fact label="Публикация" wide>
              <a href={found.publicationUrl} target="_blank" rel="noopener noreferrer">
                {found.publicationUrl}
              </a>
            </Fact>
          )}
        </dl>

        {periods.map((period) => (
          <PeriodResult key={period.period} period={period} blogger={blogger} onSettled={(id) => setSettled((list) => (list.includes(id) ? list : [...list, id]))} />
        ))}

        <p className="report__note">
          Просмотры назвал блогер по счётчику публикации, ПромоБиржа их не проверяла. Срок считаем от момента, когда блогер прислал ссылку
          {found.publishedAt ? `: ${formatMoment(found.publishedAt)}` : ''}, время ташкентское.
        </p>
      </article>
    </div>
  );
}

function Fact({ label, wide = false, children }: { label: string; wide?: boolean; children: React.ReactNode }) {
  return (
    <div className={wide ? 'report__fact--wide' : undefined}>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}

function PeriodResult({ period, blogger, onSettled }: { period: AdReportPeriod; blogger: boolean; onSettled: (fileId: string) => void }) {
  const views = viewsText(period);
  return (
    <section className="report-period" aria-label={PERIOD_LABEL[period.period]}>
      <h2 className="report-period__label">{PERIOD_LABEL[period.period]}</h2>
      {views ? (
        <>
          <p className="report-period__views">{views}</p>
          <p className="order__muted">{sourceText(period)}</p>
          {period.screenshots.map((file) => (
            <Screenshot key={file.id} file={file} onSettled={() => onSettled(file.id)} />
          ))}
        </>
      ) : (
        <p className="report-period__waiting">{waitingText(period, blogger)}</p>
      )}
    </section>
  );
}

function Screenshot({ file, onSettled }: { file: Attachment; onSettled: () => void }) {
  const link = useFileLink(file.id);
  const [broken, setBroken] = useState(false);
  const failed = link.isError || broken;
  useEffect(() => {
    if (failed) onSettled();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- сообщаем один раз, когда стало известно, что картинки не будет
  }, [failed]);

  if (failed) return <p className="order__muted">Скриншот «{file.fileName}» не загрузился. Обновите страницу.</p>;
  if (!link.url) return <Skeleton height={200} />;
  return <img className="report__shot" src={link.url} alt={`Скриншот счётчика: ${file.fileName}`} onLoad={onSettled} onError={() => setBroken(true)} />;
}
