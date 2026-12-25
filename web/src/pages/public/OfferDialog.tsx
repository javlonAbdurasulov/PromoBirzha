import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { offersApi, storeOffer } from '@/features/offers/offersApi';
import { KINDS } from '@/features/offers/offerText';
import { moneyFromSums } from '@/features/payments/paymentsApi';
import { groupDigits, sumsToMinor } from '@/features/profile/money';
import { ApiError } from '@/shared/api/problem';
import type { OfferKind } from '@/shared/api/types';
import { Button, FormAlert, Modal, Select, TextArea, TextField } from '@/shared/ui';

type Errors = Partial<Record<'title' | 'text' | 'budget', string>>;

/** Предложение блогеру (ADR 0039, 0043): обычная реклама со своей ценой или то, чего нет в прайсе. Денег здесь нет, телефон откроется, если блогеру интересно. */
export function OfferDialog({ profileId, name, onClose }: { profileId: string; name: string; onClose: () => void }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  // Один ключ на попытку: повторное нажатие или обрыв связи не отправят второе предложение.
  const [requestId] = useState(() => crypto.randomUUID());
  const [kind, setKind] = useState<OfferKind>('post');
  const [title, setTitle] = useState('');
  const [text, setText] = useState('');
  const [budget, setBudget] = useState('');
  const [errors, setErrors] = useState<Errors>({});

  const create = useMutation({
    mutationFn: () =>
      offersApi.create({ requestId, bloggerProfileId: profileId, kind, title: title.trim(), text: text.trim(), budget: budget.trim() ? moneyFromSums(budget) : null }),
    onSuccess: (offer) => {
      storeOffer(queryClient, offer);
      void navigate(`/offers/${offer.id}`);
    },
  });

  const submit = () => {
    const next: Errors = {};
    if (title.trim().length < 5) next.title = 'Коротко, о чём предложение: от 5 символов.';
    if (text.trim().length < 20) next.text = 'Опишите подробнее: от 20 символов.';
    if (budget.trim() && sumsToMinor(budget) === null) next.budget = 'Целое число сумов больше нуля или оставьте пустым.';
    setErrors(next);
    if (Object.keys(next).length === 0) create.mutate();
  };

  const failure = create.error;
  const profileNeeded = failure instanceof ApiError && (failure.code === 'order.company_profile_required' || failure.code === 'order.company_phone_required');

  return (
    <Modal
      open
      title={`Предложение для ${name}`}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button loading={create.isPending} loadingLabel="Отправляем" onClick={submit}>
            Отправить
          </Button>
        </>
      }
    >
      <div className="order-dialog">
        <Select
          label="Что предлагаете"
          options={KINDS.map((item) => ({ value: item.code, label: item.label }))}
          hint={KINDS.find((item) => item.code === kind)?.about ?? ''}
          value={kind}
          onChange={(event) => setKind(event.target.value as OfferKind)}
        />
        {kind === 'post' && <p className="order-dialog__money">Цена блогера вам подходит? Закажите сразу в разделе «Цены и даты». Здесь можно предложить свою цену или спросить её у блогера.</p>}
        <TextField
          label="Коротко о предложении"
          hint={kind === 'post' ? 'Например: пост о новом меню' : 'Например: лицо кофейни на полгода'}
          maxLength={120}
          value={title}
          error={errors.title}
          onChange={(event) => setTitle(event.target.value)}
        />
        <TextArea
          label="Подробности"
          hint={kind === 'post' ? 'Что рекламируете, на какой площадке и примерно когда' : 'Что нужно делать, как долго, что получит блогер'}
          rows={5}
          maxLength={2000}
          value={text}
          error={errors.text}
          onChange={(event) => setText(event.target.value)}
        />
        <TextField
          label="Бюджет, сум"
          hint="Не знаете — оставьте пустым: цену назовёт блогер. Деньги сейчас не списываются"
          inputMode="numeric"
          value={budget}
          error={errors.budget}
          onChange={(event) => setBudget(groupDigits(event.target.value))}
        />
        <p className="order-dialog__money">Блогер ответит в течение 14 дней: назовёт цену или предложит обсудить. Если ему интересно, вы увидите телефоны друг друга и сможете переписываться на сайте.</p>
        {failure && (
          <FormAlert>
            <span>{describeError(failure)}</span>
            {profileNeeded && <Link to="/company">Заполнить профиль компании</Link>}
          </FormAlert>
        )}
      </div>
    </Modal>
  );
}
