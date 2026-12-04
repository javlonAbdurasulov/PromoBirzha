import { Link } from 'react-router';
import { AuthLayout } from './AuthLayout';
import { ResendForm } from './ResendForm';

export function ForgotPasswordPage() {
  return (
    <AuthLayout title="Восстановление пароля" lead="Пришлём ссылку, по которой можно задать новый пароль.">
      <ResendForm kind="reset" />
      <div className="auth__links">
        <Link to="/login">Вспомнили пароль? Войти</Link>
      </div>
    </AuthLayout>
  );
}
