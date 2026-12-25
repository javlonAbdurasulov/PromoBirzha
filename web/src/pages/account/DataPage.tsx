import { zodResolver } from '@hookform/resolvers/zod';
import { Download, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { useForm } from 'react-hook-form';
import { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { passwordOnlySchema } from '@/features/auth/schemas';
import { applyServerErrors, describeError } from '@/features/auth/serverErrors';
import type { Me } from '@/shared/api/types';
import { signedOutEverywhere, useSession } from '@/shared/auth';
import { Button, Card, FormAlert, Modal, TextField, useToast } from '@/shared/ui';
import './account.css';

/** Сохранить файл из ответа: ссылка на blob и «клик» по ней. */
function saveFile(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.append(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

const DELETED_NOTICE = 'Аккаунт удалён. Письмо об этом отправили на вашу почту.';

/** Мои данные: копия всего, что о вас хранится, и удаление аккаунта. */
export function DataPage() {
  const session = useSession();
  if (session.status !== 'authenticated') return null;
  return (
    <div className="page security">
      <div>
        <h1 className="page__title">Мои данные</h1>
        <p className="page__lead">Скачайте всё, что ПромоБиржа о вас хранит, или удалите аккаунт.</p>
      </div>
      <ExportSection />
      <DeleteSection user={session.user} />
    </div>
  );
}

function ExportSection() {
  const toast = useToast();
  const [exporting, setExporting] = useState(false);

  const download = async () => {
    setExporting(true);
    try {
      const { blob, fileName } = await authApi.exportData();
      saveFile(blob, fileName);
      toast.show('Файл с вашими данными сохранён.', 'success');
    } catch (error) {
      toast.show(describeError(error), 'error');
    } finally {
      setExporting(false);
    }
  };

  return (
    <Card className="security__section" aria-labelledby="export-title">
      <div>
        <h2 id="export-title">Копия данных</h2>
        <p className="security__text">
          Один JSON-файл: профиль, согласия с документами, устройства, заказы, ваши сообщения и отзывы, пополнения и выплаты.
          Пароль и полные реквизиты в файл не попадают.
        </p>
      </div>
      <div className="security__actions">
        <Button variant="secondary" onClick={() => void download()} loading={exporting} loadingLabel="Готовим файл">
          <Download size={18} strokeWidth={1.75} aria-hidden="true" />
          Скачать мои данные
        </Button>
      </div>
    </Card>
  );
}

function DeleteSection({ user }: { user: Me }) {
  const [deleting, setDeleting] = useState(false);
  const staff = user.role !== 'blogger' && user.role !== 'company';

  return (
    <Card className="security__section" aria-labelledby="delete-title">
      <div>
        <h2 id="delete-title">Удаление аккаунта</h2>
        <p className="security__text">
          {staff
            ? 'Аккаунт сотрудника удаляет администратор.'
            : user.hasPassword === false
              ? 'Удаление подтверждается паролем, а вы входите через Google и пароля у аккаунта ещё нет. Сначала задайте его.'
              : 'Профиль пропадёт из каталога, все устройства выйдут. Удалить можно, когда нет незакрытых заказов и денег на кошельке.'}
        </p>
      </div>
      {!staff && user.hasPassword === false && (
        <div>
          <Link to="/account/security">Задать пароль</Link>
        </div>
      )}
      {!staff && user.hasPassword !== false && (
        <div className="security__actions">
          <Button variant="ghost" className="security__danger" onClick={() => setDeleting(true)}>
            <Trash2 size={18} strokeWidth={1.75} aria-hidden="true" />
            Удалить аккаунт
          </Button>
        </div>
      )}
      <DeleteAccountDialog open={deleting} twoFactor={user.twoFactorEnabled} onClose={() => setDeleting(false)} />
    </Card>
  );
}

const deleteSchema = passwordOnlySchema.extend({ code: z.string().trim() });
type DeleteForm = z.infer<typeof deleteSchema>;

function DeleteAccountDialog({ open, twoFactor, onClose }: { open: boolean; twoFactor: boolean; onClose: () => void }) {
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<DeleteForm>({ resolver: zodResolver(deleteSchema), defaultValues: { password: '', code: '' } });

  const close = () => {
    reset();
    setFormError(null);
    onClose();
  };

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    if (twoFactor && form.code.length < 6) {
      setError('code', { type: 'required', message: 'Введите код из приложения или код восстановления.' }, { shouldFocus: true });
      return;
    }
    try {
      await authApi.deleteAccount({ password: form.password, code: twoFactor ? form.code : null });
      signedOutEverywhere(DELETED_NOTICE);
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['password', 'code']));
    }
  });

  return (
    <Modal
      open={open}
      title="Удалить аккаунт?"
      onClose={close}
      actions={
        <>
          <Button variant="ghost" onClick={close}>
            Оставить
          </Button>
          <Button variant="danger" type="submit" form="delete-account" loading={isSubmitting} loadingLabel="Удаляем">
            Удалить навсегда
          </Button>
        </>
      }
    >
      <ul className="security__list">
        <li>Профиль пропадёт из каталога, имя, описание и фото сотрутся, все устройства выйдут.</li>
        <li>Прошлые сделки, платежи и чеки останутся у нас для учёта — без связи с вашей почтой.</li>
        <li>Вернуть аккаунт нельзя. Почту можно будет зарегистрировать заново.</li>
      </ul>
      <p className="security__text">Удалить можно, когда нет незакрытых заказов, денег на кошельке и выплат в пути.</p>
      {formError && <FormAlert>{formError}</FormAlert>}
      <form id="delete-account" className="security__form" onSubmit={onSubmit} noValidate>
        <TextField label="Пароль" type="password" autoComplete="current-password" error={errors.password?.message} {...register('password')} />
        {twoFactor && (
          <TextField
            label="Код из приложения"
            inputMode="numeric"
            autoComplete="one-time-code"
            hint="Или код восстановления."
            error={errors.code?.message}
            {...register('code')}
          />
        )}
      </form>
    </Modal>
  );
}
