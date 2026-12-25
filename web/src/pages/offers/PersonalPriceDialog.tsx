import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { moneyFromSums } from '@/features/payments/paymentsApi';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { groupDigits, sumsToMinor } from '@/features/profile/money';
import { personalPriceKeys, personalPricesApi } from '@/features/profile/personalPrices';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, FormAlert, Modal, Select, Skeleton, TextField, useToast } from '@/shared/ui';

/** Персональная цена для одного заказчика (ADR 0045): ниже прайса, видят её только он и блогер. */
export function PersonalPriceDialog({ customerId, name, onClose }: { customerId: string; name: string; onClose: () => void }) {
  const toast = useToast();
  const queryClient = useQueryClient();
  const profile = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger });
  const [chosen, setChosen] = useState('');
  const [price, setPrice] = useState('');
  const [error, setError] = useState<string | null>(null);

  const offers = (profile.data?.channels ?? []).flatMap((channel) => channel.prices.map((listed) => ({ key: `${channel.id}:${listed.format}`, channel, listed })));
  const offer = offers.find((item) => item.key === chosen) ?? offers[0];

  const save = useMutation({
    mutationFn: () => {
      if (!offer) throw new Error('Нечего сохранять: прайс пуст.');
      return personalPricesApi.set({ customerProfileId: customerId, channelId: offer.channel.id, format: offer.listed.format, price: moneyFromSums(price) });
    },
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: personalPriceKeys.given });
      toast.show(`Цена сохранена. ${name} уже видит её в вашем профиле.`, 'success');
      onClose();
    },
  });
  const server = save.error instanceof ApiError ? (save.error.fieldErrors['price']?.[0] ?? null) : null;

  const submit = () => {
    const minor = sumsToMinor(price);
    const problem =
      minor === null ? 'Целое число сумов больше нуля.' : offer && BigInt(minor) >= BigInt(offer.listed.price.amount) ? 'Персональная цена должна быть ниже прайса.' : null;
    setError(problem);
    if (!problem) save.mutate();
  };

  return (
    <Modal
      open
      title={`Персональная цена: ${name}`}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button loading={save.isPending} loadingLabel="Сохраняем" disabled={!offer} onClick={submit}>
            Сохранить
          </Button>
        </>
      }
    >
      {profile.isPending ? (
        <Skeleton height={160} />
      ) : (
        <div className="order-dialog">
          {!offer ? (
            <FormAlert>
              <span>
                В прайсе пока нет цен. <Link to="/blogger/channels">Добавить цены</Link>
              </span>
            </FormAlert>
          ) : (
            <>
              <Select
                label="Что продаёте"
                options={offers.map(({ key, channel, listed }) => ({
                  value: key,
                  label: `${formatLabel(channel.platform, listed.format)}, ${PLATFORM_LABEL[channel.platform]} @${channel.handle}`,
                }))}
                value={offer.key}
                onChange={(event) => setChosen(event.target.value)}
              />
              <TextField
                label="Цена для этого заказчика, сум"
                hint={`В прайсе — ${formatMoney(offer.listed.price)}`}
                inputMode="numeric"
                value={price}
                error={error ?? server ?? undefined}
                onChange={(event) => setPrice(groupDigits(event.target.value))}
              />
              <p className="order-dialog__money">
                Остальные видят прежнюю цену. Вся сумма идёт через сайт, без наличной части. Если цена в прайсе станет ниже, заказчик заплатит её.
              </p>
            </>
          )}
          {save.isError && !server && <FormAlert>{describeError(save.error)}</FormAlert>}
        </div>
      )}
    </Modal>
  );
}
