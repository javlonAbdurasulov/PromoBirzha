import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { BadgeCheck, ExternalLink } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { MediaUploader } from '@/features/files/MediaUploader';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { groupDigits } from '@/features/profile/money';
import { portfolioApi, portfolioKeys } from '@/features/profile/portfolioApi';
import { toNumber } from '@/shared/api/required';
import type { PortfolioItem } from '@/shared/api/types';
import { formatCompact, compactWord } from '@/shared/lib/format';
import { formatDayMonthShort } from '@/shared/lib/date';
import { Button, Card, EmptyState, FormAlert, Skeleton, TextField, useToast } from '@/shared/ui';

export const MAX_WORKS = 9;
const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };

const digits = (value: string) => value.replace(/\D/g, '');

/** «≈ 45 тыс. просмотров (со слов блогера)» — цифра всегда с пояснением, чья она. */
function viewsLine(views: number | string | null): string | null {
  const count = toNumber(views);
  return count === null ? null : `≈ ${formatCompact(count, 0)} ${compactWord(count, VIEWS)} — со слов блогера`;
}

/**
 * «Лучшие работы» в кабинете (ADR 0029): до 9 постов, рилсов и видео. Свою работу — ссылкой; работу из сделки
 * добавляют в заказе, она отмечена «подтверждено сделкой». Обложка — по желанию, иначе значок площадки.
 */
export function PortfolioSection() {
  const works = useQuery({ queryKey: portfolioKeys.own, queryFn: portfolioApi.own });
  const items = works.data ?? [];

  return (
    <Card className="cabinet__section" role="region" aria-labelledby="portfolio-title">
      <div>
        <h2 id="portfolio-title">Лучшие работы</h2>
        <p className="cabinet__text">
          До {MAX_WORKS} постов, рилсов или видео: где вы рекламируете или показываете свой контент. Заказчик увидит их в профиле.
          Работу из сделки на сайте добавьте в заказе — она будет отмечена «подтверждено сделкой».
        </p>
      </div>
      {works.isPending ? (
        <Skeleton height={96} />
      ) : (
        <>
          {items.length === 0 && (
            <EmptyState title="Работ пока нет" description="Добавьте 2–3 лучших поста: профиль с примерами выбирают чаще." />
          )}
          {items.length > 0 && (
            <ul className="portfolio-own">
              {items.map((item) => (
                <OwnWork key={item.id} item={item} />
              ))}
            </ul>
          )}
          {items.length < MAX_WORKS ? (
            <AddWork />
          ) : (
            <p className="cabinet__text">В портфолио {MAX_WORKS} работ — это максимум. Удалите одну, чтобы добавить новую.</p>
          )}
        </>
      )}
    </Card>
  );
}

function AddWork() {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [url, setUrl] = useState('');
  const [caption, setCaption] = useState('');
  const [views, setViews] = useState('');
  const [error, setError] = useState<string | null>(null);
  const add = useMutation({
    mutationFn: portfolioApi.add,
    onSuccess: (item) => {
      queryClient.setQueryData<PortfolioItem[]>(portfolioKeys.own, (list) => [...(list ?? []), item]);
      setUrl('');
      setCaption('');
      setViews('');
      toast.show('Работа добавлена. Добавьте обложку — так её заметят быстрее.', 'success');
    },
    onError: (failure) => setError(describeError(failure)),
  });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError(null);
    add.mutate({ url: url.trim(), caption: caption.trim(), views: views ? Number(digits(views)) : null });
  };

  return (
    <form className="portfolio-add" onSubmit={submit} noValidate aria-label="Добавить работу">
      {error && <FormAlert>{error}</FormAlert>}
      <TextField
        label="Ссылка на пост или видео"
        hint="https://… в Telegram, Instagram, TikTok или YouTube"
        inputMode="url"
        autoCapitalize="none"
        autoCorrect="off"
        value={url}
        onChange={(event) => setUrl(event.target.value)}
      />
      <TextField
        label="Подпись"
        hint="Что рекламировали или о чём ролик: «Рилс для кофейни Kofe Lab»"
        maxLength={150}
        value={caption}
        onChange={(event) => setCaption(event.target.value)}
      />
      <TextField
        label="Просмотры этой публикации"
        hint="Необязательно. Заказчик увидит пометку «со слов блогера»"
        inputMode="numeric"
        value={views}
        onChange={(event) => setViews(groupDigits(digits(event.target.value)))}
      />
      <div>
        <Button type="submit" variant="secondary" loading={add.isPending} loadingLabel="Добавляем" disabled={!url.trim() || caption.trim().length < 2}>
          Добавить работу
        </Button>
      </div>
    </form>
  );
}

function OwnWork({ item }: { item: PortfolioItem }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const [editing, setEditing] = useState(false);
  const [caption, setCaption] = useState(item.caption);
  const [views, setViews] = useState(item.views === null ? '' : groupDigits(String(item.views)));
  const replace = (next: PortfolioItem) =>
    queryClient.setQueryData<PortfolioItem[]>(portfolioKeys.own, (list) => (list ?? []).map((i) => (i.id === next.id ? next : i)));

  const update = useMutation({
    mutationFn: () => portfolioApi.update(item.id, { caption: caption.trim(), views: views ? Number(digits(views)) : null }),
    onSuccess: (next) => {
      replace(next);
      setEditing(false);
      toast.show('Работа сохранена.', 'success');
    },
    onError: (failure) => toast.show(describeError(failure), 'error'),
  });
  const remove = useMutation({
    mutationFn: () => portfolioApi.remove(item.id),
    onSuccess: () => {
      queryClient.setQueryData<PortfolioItem[]>(portfolioKeys.own, (list) => (list ?? []).filter((i) => i.id !== item.id));
      toast.show('Работа удалена.', 'success');
    },
    onError: (failure) => toast.show(describeError(failure), 'error'),
  });

  return (
    <li className="portfolio-own__item">
      <MediaUploader
        purpose="portfolioCover"
        shape="square"
        title="Обложка"
        hint="Кадр из ролика или скриншот поста."
        currentUrl={item.coverUrl}
        placeholder={<span className="portfolio-own__placeholder">{PLATFORM_LABEL[item.platform]}</span>}
        save={async (fileId) => {
          replace(await portfolioApi.setCover(item.id, fileId));
        }}
      />
      <div className="portfolio-own__body">
        {editing ? (
          <>
            <TextField label="Подпись" maxLength={150} value={caption} onChange={(event) => setCaption(event.target.value)} />
            {!item.fromDeal && (
              <TextField
                label="Просмотры этой публикации"
                inputMode="numeric"
                value={views}
                onChange={(event) => setViews(groupDigits(digits(event.target.value)))}
              />
            )}
            <div className="portfolio-own__actions">
              <Button onClick={() => update.mutate()} loading={update.isPending} loadingLabel="Сохраняем" disabled={caption.trim().length < 2}>
                Сохранить
              </Button>
              <Button variant="ghost" onClick={() => setEditing(false)}>
                Отмена
              </Button>
            </div>
          </>
        ) : (
          <>
            <p className="portfolio-own__caption">{item.caption}</p>
            <p className="cabinet__text">
              {PLATFORM_LABEL[item.platform]}
              {item.fromDeal && item.dealOn ? `, сделка через сайт ${formatDayMonthShort(item.dealOn)}` : ''}
              {viewsLine(item.views) ? ` · ${viewsLine(item.views)}` : ''}
            </p>
            {item.fromDeal && (
              <p className="portfolio-deal">
                <BadgeCheck size={14} strokeWidth={2} aria-hidden="true" />
                Подтверждено сделкой
              </p>
            )}
            <div className="portfolio-own__actions">
              <a className="btn btn--ghost" href={item.url} target="_blank" rel="noopener noreferrer">
                <ExternalLink size={16} strokeWidth={1.75} aria-hidden="true" />
                <span className="btn__label">Открыть</span>
              </a>
              <Button variant="ghost" onClick={() => setEditing(true)}>
                Изменить
              </Button>
              <Button variant="ghost" onClick={() => remove.mutate()} loading={remove.isPending} loadingLabel="Удаляем" aria-label={`Удалить работу: ${item.caption}`}>
                Удалить
              </Button>
            </div>
          </>
        )}
      </div>
    </li>
  );
}
