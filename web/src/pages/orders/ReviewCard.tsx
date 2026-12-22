import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Star } from 'lucide-react';
import { useId, useState, type FormEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { refreshOrder } from '@/features/orders/orderLive';
import { ordersApi } from '@/features/orders/ordersApi';
import { ApiError } from '@/shared/api/problem';
import type { AccountRole, Order } from '@/shared/api/types';
import { Button, Card, FormAlert, TextArea, useToast } from '@/shared/ui';

const MAX_TEXT = 1000;
const STARS = [1, 2, 3, 4, 5] as const;
const STAR_LABEL: Record<(typeof STARS)[number], string> = {
  1: '1 — плохо',
  2: '2 — так себе',
  3: '3 — нормально',
  4: '4 — хорошо',
  5: '5 — отлично',
};

/** Отзыв о другой стороне после выполненного заказа: один раз, в течение 30 дней. */
export function ReviewCard({ order, role }: { order: Order; role: AccountRole }) {
  const queryClient = useQueryClient();
  const toast = useToast();
  const titleId = useId();
  const name = useId();
  const [rating, setRating] = useState<number | null>(null);
  const [text, setText] = useState('');
  const [ratingError, setRatingError] = useState<string | null>(null);
  const aboutBlogger = role !== 'blogger';
  const review = useMutation({
    mutationFn: () => ordersApi.review(order.id, rating ?? 0, text.trim() || null),
    onSuccess: async () => {
      await refreshOrder(queryClient, order.id);
      toast.show('Спасибо, отзыв сохранён.', 'success');
    },
  });

  if (order.reviewedByMe) {
    return (
      <Card className="order__section" aria-labelledby={titleId}>
        <h2 id={titleId}>Отзыв</h2>
        <p>{aboutBlogger ? 'Вы оставили отзыв, он виден в профиле блогера.' : order.customerIsBlogger ? 'Вы оставили отзыв о заказчике.' : 'Вы оставили отзыв, он виден на странице компании.'}</p>
      </Card>
    );
  }

  const textError = review.error instanceof ApiError ? (review.error.fieldErrors['text']?.[0] ?? null) : null;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (rating === null) {
      setRatingError('Поставьте оценку от 1 до 5.');
      return;
    }
    setRatingError(null);
    review.mutate();
  };

  return (
    <Card className="order__section review-form" aria-labelledby={titleId}>
      <h2 id={titleId}>{aboutBlogger ? 'Оцените работу блогера' : 'Оцените заказчика'}</h2>
      <p className="order__muted">
        {aboutBlogger
          ? 'Оценку и отзыв увидят другие компании в профиле блогера. Изменить их потом нельзя.'
          : order.customerIsBlogger
            ? 'Изменить отзыв потом нельзя.'
            : 'Оценку и отзыв увидят другие блогеры на странице компании. Изменить их потом нельзя.'}
      </p>
      {review.isError && !textError && <FormAlert>{describeError(review.error)}</FormAlert>}
      <form className="review-form__body" onSubmit={submit} noValidate>
        <fieldset className="stars" aria-describedby={ratingError ? `${name}-error` : undefined}>
          <legend className="field__label">Оценка</legend>
          <div className="stars__row">
            {STARS.map((value) => (
              <label key={value} className={`stars__star${rating !== null && value <= rating ? ' stars__star--on' : ''}`}>
                <input
                  type="radio"
                  name={name}
                  value={value}
                  checked={rating === value}
                  className="visually-hidden"
                  onChange={() => setRating(value)}
                />
                <Star size={26} strokeWidth={1.75} aria-hidden="true" />
                <span className="visually-hidden">{STAR_LABEL[value]}</span>
              </label>
            ))}
            {rating !== null && <span className="stars__caption">{STAR_LABEL[rating as (typeof STARS)[number]]}</span>}
          </div>
          {ratingError && (
            <span id={`${name}-error`} className="field__error" role="alert">
              {ratingError}
            </span>
          )}
        </fieldset>
        <TextArea
          label="Отзыв, если хотите"
          rows={3}
          maxLength={MAX_TEXT}
          value={text}
          hint={aboutBlogger ? 'Что получилось, вышел ли пост вовремя, как общался блогер.' : 'Понятной ли была задача, как общался заказчик.'}
          error={textError ?? undefined}
          onChange={(event) => setText(event.target.value)}
        />
        <div className="order__actions">
          <Button type="submit" loading={review.isPending} loadingLabel="Сохраняем отзыв">
            Оставить отзыв
          </Button>
        </div>
      </form>
    </Card>
  );
}
