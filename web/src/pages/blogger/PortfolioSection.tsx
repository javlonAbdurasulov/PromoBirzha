import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { BadgeCheck, ExternalLink } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { MediaUploader } from '@/features/files/MediaUploader';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { portfolioApi, portfolioKeys } from '@/features/profile/portfolioApi';
import type { PortfolioItem } from '@/shared/api/types';
import { formatDayMonthShort } from '@/shared/lib/date';
import { Button, Card, EmptyState, FormAlert, Skeleton, TextArea, TextField, useToast } from '@/shared/ui';

export const MAX_WORKS = 9;
const COMMENT_MAX = 300;
const COMMENT_HINT = 'Необязательно. Например: что хотел заказчик и как вы это сняли. Имя заказчика пишите, только если он не против';

/**
 * «Лучшие работы» в кабинете (ADR 0029): до 9 постов, рилсов и видео. Свою работу — ссылкой; работу из сделки
 * добавляют в заказе, она отмечена «подтверждено сделкой». Видео остаётся на площадке, у нас — ссылка, обложка и комментарий (ADR 0046).
 */
export function PortfolioSection() {
  const works = useQuery({ queryKey: portfolioKeys.own, queryFn: portfolioApi.own });
  const items = works.data ?? [];

  return (
    <Card className="cabinet__section" role="region" aria-labelledby="portfolio-title">
      <div>
        <h2 id="portfolio-title">Лучшие работы</h2>
        <p className="cabinet__text">
          До {MAX_WORKS} постов, рилсов или видео: где вы рекламируете или показываете свой контент. Видео останется на своей площадке, а заказчик посмотрит его прямо в вашем профиле.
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
  const [error, setError] = useState<string | null>(null);
  const add = useMutation({
    mutationFn: portfolioApi.add,
    onSuccess: (item) => {
      queryClient.setQueryData<PortfolioItem[]>(portfolioKeys.own, (list) => [...(list ?? []), item]);
      setUrl('');
      setCaption('');
      toast.show('Работа добавлена. Заказчик уже видит её в вашем профиле.', 'success');
    },
    onError: (failure) => setError(describeError(failure)),
  });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError(null);
    add.mutate({ url: url.trim(), caption: caption.trim() });
  };

  return (
    <form className="portfolio-add" onSubmit={submit} noValidate aria-label="Добавить работу">
      {error && <FormAlert>{error}</FormAlert>}
      <TextField
        label="Ссылка на пост или видео"
        hint="https://… в Telegram, Instagram, TikTok или YouTube. Аккаунт должен быть открытым"
        inputMode="url"
        autoCapitalize="none"
        autoCorrect="off"
        value={url}
        onChange={(event) => setUrl(event.target.value)}
      />
      <TextArea label="Комментарий" hint={COMMENT_HINT} rows={3} maxLength={COMMENT_MAX} value={caption} onChange={(event) => setCaption(event.target.value)} />
      <div>
        <Button type="submit" variant="secondary" loading={add.isPending} loadingLabel="Добавляем" disabled={!url.trim()}>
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
  const replace = (next: PortfolioItem) =>
    queryClient.setQueryData<PortfolioItem[]>(portfolioKeys.own, (list) => (list ?? []).map((i) => (i.id === next.id ? next : i)));

  const update = useMutation({
    mutationFn: () => portfolioApi.update(item.id, { caption: caption.trim(), views: item.views }),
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
        hint={
          item.platform === 'tikTok'
            ? 'Кадр из видео, лучше вертикальный. У TikTok обложка сама не появится — поставьте свою.'
            : `Можно не ставить: в профиле обложка возьмётся из ${PLATFORM_LABEL[item.platform]}. Свою — той же формы, что и видео.`
        }
        currentUrl={item.coverUrl}
        placeholder={<span className="portfolio-own__placeholder">{PLATFORM_LABEL[item.platform]}</span>}
        save={async (fileId) => {
          replace(await portfolioApi.setCover(item.id, fileId));
        }}
      />
      <div className="portfolio-own__body">
        {editing ? (
          <>
            <TextArea label="Комментарий" rows={3} maxLength={COMMENT_MAX} value={caption} onChange={(event) => setCaption(event.target.value)} />
            <div className="portfolio-own__actions">
              <Button onClick={() => update.mutate()} loading={update.isPending} loadingLabel="Сохраняем">
                Сохранить
              </Button>
              <Button variant="ghost" onClick={() => setEditing(false)}>
                Отмена
              </Button>
            </div>
          </>
        ) : (
          <>
            <p className="portfolio-own__caption">{item.caption || 'Без комментария'}</p>
            <p className="cabinet__text">
              {PLATFORM_LABEL[item.platform]}
              {item.fromDeal && item.dealOn ? `, сделка через сайт ${formatDayMonthShort(item.dealOn)}` : ''}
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
              <Button variant="ghost" onClick={() => remove.mutate()} loading={remove.isPending} loadingLabel="Удаляем" aria-label={`Удалить работу: ${item.caption || item.url}`}>
                Удалить
              </Button>
            </div>
          </>
        )}
      </div>
    </li>
  );
}
