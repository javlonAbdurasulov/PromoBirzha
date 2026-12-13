import { useMutation } from '@tanstack/react-query';
import { CalendarClock, Check, Clock3, Copy, ExternalLink, Pencil, ShieldCheck, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import {
  priceAmount,
  priceTerms,
  STATS_STALE_DAYS,
  statsAreStale,
  statsDateText,
  subscribersText,
  viewsPeriodText,
  viewsText,
} from '@/features/profile/stats';
import { VerificationBadge } from '@/entities';
import type { Market, OwnChannel } from '@/shared/api/types';
import { Button, FormAlert, useToast } from '@/shared/ui';
import { AudienceSection } from './AudienceSection';
import { PricesEditor } from './PricesEditor';
import { StatsProof } from './StatsProof';
import { useProfileCache } from './useProfileCache';

interface ChannelRowProps {
  channel: OwnChannel;
  market: Market;
  onEdit: () => void;
  onRemove: () => void;
}

/** Строка площадки: кто → охват → цены, и отдельно — подтверждение, что аккаунт ваш. */
export function ChannelRow({ channel, market, onEdit, onRemove }: ChannelRowProps) {
  const [editingPrices, setEditingPrices] = useState(false);
  const views = viewsText(channel.stats);
  const period = viewsPeriodText(channel.stats);
  const platform = market.platforms.find((p) => p.code === channel.platform);

  return (
    <li className="channel">
      <div className="channel__main">
        <div className="channel__who">
          <span className="channel__platform">{PLATFORM_LABEL[channel.platform]}</span>
          <a className="channel__handle" href={channel.url} target="_blank" rel="noopener noreferrer">
            @{channel.handle}
            <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
            <span className="visually-hidden"> (откроется в новой вкладке)</span>
          </a>
          <span className="channel__meta">{subscribersText(channel.stats)}</span>
          <span className="channel__meta">{statsDateText(channel.stats)}</span>
        </div>

        <div className="channel__reach">
          {views ? (
            <>
              <span className="channel__views">{views}</span>
              <VerificationBadge level={channel.stats.statsLevel} />
              {period && <span className="channel__meta">{period}</span>}
            </>
          ) : (
            <span className="channel__meta">Просмотры не указаны</span>
          )}
        </div>

        <div className="channel__actions">
          <Button variant="ghost" icon={<Pencil size={16} strokeWidth={1.75} />} onClick={onEdit}>
            Изменить
          </Button>
          <Button variant="ghost" icon={<Trash2 size={16} strokeWidth={1.75} />} onClick={onRemove} aria-label={`Удалить ${PLATFORM_LABEL[channel.platform]} @${channel.handle}`}>
            Удалить
          </Button>
        </div>
      </div>

      <StaleStats channel={channel} onEdit={onEdit} />
      <Ownership channel={channel} />
      <StatsProof channel={channel} />
      <AudienceSection channel={channel} />

      <div className="channel__prices">
        {!channel.adsAllowed && (
          <FormAlert>Реклама на этой площадке запрещена на рынке. Цены заказчикам не показываются.</FormAlert>
        )}
        {editingPrices && platform ? (
          <PricesEditor channel={channel} formats={platform.formats} onDone={() => setEditingPrices(false)} />
        ) : (
          <>
            {channel.prices.length === 0 ? (
              <p className="channel__meta">Цены не указаны — заказчики не смогут выбрать эту площадку.</p>
            ) : (
              <ul className="prices">
                {channel.prices.map((price) => (
                  <li key={price.format}>
                    <span>{priceTerms(channel.platform, price)}</span>
                    <strong>{priceAmount(price)}</strong>
                  </li>
                ))}
              </ul>
            )}
            {channel.adsAllowed && (
              <div>
                <Button variant="secondary" onClick={() => setEditingPrices(true)}>
                  {channel.prices.length === 0 ? 'Указать цены' : 'Изменить цены'}
                </Button>
              </div>
            )}
          </>
        )}
      </div>
    </li>
  );
}

/**
 * Цифрам больше месяца: заказчики видят «давно не обновлялось». Блогер либо меняет цифры,
 * либо одной кнопкой подтверждает, что они прежние, — тогда сдвигается только дата.
 */
function StaleStats({ channel, onEdit }: { channel: OwnChannel; onEdit: () => void }) {
  const toast = useToast();
  const cache = useProfileCache();
  const confirm = useMutation({
    mutationFn: () => profileApi.confirmStatsActual(channel.id),
    onSuccess: (updated) => {
      cache.setChannel(updated);
      toast.show('Готово: цифры отмечены на сегодня.', 'success');
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  if (!statsAreStale(channel.stats)) return null;

  return (
    <div className="stale-stats" role="status">
      <p>
        <CalendarClock size={18} strokeWidth={1.75} aria-hidden="true" />
        <span>
          Цифрам больше {STATS_STALE_DAYS} дней — заказчики видят пометку «давно не обновлялось». Обновите подписчиков и просмотры
          или подтвердите, что они прежние.
        </span>
      </p>
      <div className="stale-stats__actions">
        <Button variant="secondary" onClick={onEdit}>
          Обновить цифры
        </Button>
        <Button variant="ghost" onClick={() => confirm.mutate()} loading={confirm.isPending} loadingLabel="Сохраняем">
          Цифры прежние
        </Button>
      </div>
    </div>
  );
}

/** Подтверждение владения: код в описании аккаунта, проверяет модератор. */
function Ownership({ channel }: { channel: OwnChannel }) {
  const toast = useToast();
  const cache = useProfileCache();
  const [copied, setCopied] = useState(false);
  const { status, code, rejectReason } = channel.ownership;

  const check = useMutation({
    mutationFn: () => profileApi.requestOwnershipCheck(channel.id),
    onSuccess: (updated) => {
      cache.setChannel(updated);
      toast.show('Отправили на проверку. Не удаляйте код из описания до решения модератора.', 'success');
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  if (status === 'verified') {
    return (
      <p className="ownership ownership--verified">
        <ShieldCheck size={18} strokeWidth={1.75} aria-hidden="true" />
        Аккаунт подтверждён: заказчики видят, что он ваш.
      </p>
    );
  }

  if (status === 'pending') {
    return (
      <p className="ownership ownership--pending">
        <Clock3 size={18} strokeWidth={1.75} aria-hidden="true" />
        Ждёт проверки модератора. Код {code} пока не удаляйте из описания.
      </p>
    );
  }

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(code);
      setCopied(true);
    } catch {
      toast.show('Не удалось скопировать — выделите код вручную.', 'error');
    }
  };

  return (
    <div className="ownership ownership--todo">
      {status === 'rejected' && rejectReason && (
        <FormAlert>
          <strong>Модератор не подтвердил аккаунт.</strong>
          <span>{rejectReason}</span>
        </FormAlert>
      )}
      <p>
        Подтвердите, что аккаунт ваш: вставьте код в описание {PLATFORM_LABEL[channel.platform]}-аккаунта и нажмите «Проверить».
        Без этого профиль не поднимается в каталоге. После проверки код можно удалить.
      </p>
      <div className="ownership__row">
        <code className="ownership__code">{code}</code>
        <Button variant="ghost" onClick={copy} icon={copied ? <Check size={16} strokeWidth={1.75} /> : <Copy size={16} strokeWidth={1.75} />}>
          {copied ? 'Скопировано' : 'Скопировать'}
        </Button>
        <Button onClick={() => check.mutate()} loading={check.isPending} loadingLabel="Отправляем">
          Код в описании — проверить
        </Button>
      </div>
    </div>
  );
}
