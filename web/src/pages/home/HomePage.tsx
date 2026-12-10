import { useQuery } from '@tanstack/react-query';
import { BadgeCheck, FileCheck2, Megaphone, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { Link, Navigate } from 'react-router';
import { AvailabilityPicker, BloggerRow } from '@/entities';
import { PageLoader } from '@/app/guards';
import { homeFor } from '@/features/auth/homeFor';
import { catalogApi, catalogKeys, toSummary } from '@/features/catalog/catalogApi';
import type { CatalogApiQuery } from '@/features/catalog/catalogFilters';
import { useSession } from '@/shared/auth';
import { formatOnDate } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { Card, useBackState } from '@/shared/ui';
import { demoWeek } from '../demoCatalog';
import './home.css';

const NB = ' ';
const SAMPLE_PRICE = { amount: '120000000', currency: 'UZS' };
const FEATURED: CatalogApiQuery = { platform: 'telegram', format: 'post', pageSize: '3' };

/** Главная: гостю — что это и как работает, вошедшему — сразу его кабинет. */
export function HomePage() {
  const session = useSession();
  if (session.status === 'loading') return <PageLoader />;
  if (session.status === 'authenticated') return <Navigate to={homeFor(session.user.role)} replace />;
  return <Landing />;
}

function Landing() {
  return (
    <div className="home">
      <Hero />
      <Steps />
      <Audiences />
      <Featured />
      <Guarantees />
    </div>
  );
}

function Hero() {
  const [week] = useState(() => demoWeek());
  const [day, setDay] = useState<string | null>(null);

  return (
    <section className="home-hero" aria-labelledby="home-title">
      <div className="home-hero__text">
        <h1 id="home-title" className="home-hero__title">
          {`Реклама у${NB}блогеров Узбекистана с${NB}оплатой после выхода поста`}
        </h1>
        <p className="home-hero__lead">
          {`Выберите блогера и${NB}свободный день. Деньги ждут на${NB}площадке и${NB}уходят блогеру, только когда вы подтвердили публикацию.`}
        </p>
        <div className="home-hero__actions">
          <Link className="btn btn--primary" to="/catalog">
            <span className="btn__label">Найти блогера</span>
          </Link>
          <Link className="btn btn--secondary" to="/register?as=blogger">
            <span className="btn__label">Я блогер</span>
          </Link>
        </div>
      </div>

      <Card level="panel" className="home-deal" aria-label="Как выглядит заказ">
        <div className="home-deal__head">
          <div>
            <p className="home-deal__who">@tashkent_eats</p>
            <p className="home-deal__format">{`Пост в${NB}Telegram-канале, закреп на${NB}24${NB}часа`}</p>
          </div>
          <p className="home-deal__price">{formatMoney(SAMPLE_PRICE)}</p>
        </div>
        <AvailabilityPicker days={week} value={day} onChange={setDay} legend="Свободные дни блогера" />
        <p className="home-deal__note">
          <ShieldCheck size={18} strokeWidth={1.75} aria-hidden="true" />
          {day
            ? `Выход ${formatOnDate(day)}. Блогер получит деньги после вашего подтверждения.`
            : `Так выглядит заказ: блогер, формат, цена и${NB}его свободные дни. Выберите день.`}
        </p>
      </Card>
    </section>
  );
}

const STEPS = [
  { title: 'Выбираете блогера и день', text: 'Каталог показывает охваты, уровень их проверки, цену формата и свободные даты.' },
  { title: 'Оплачиваете через Payme или Click', text: 'Деньги замораживаются на площадке, на каждую оплату приходит чек.' },
  { title: 'Блогер публикует рекламу', text: 'Задача, пометка «Реклама» и переписка — в карточке заказа.' },
  { title: 'Вы подтверждаете — блогер получает деньги', text: 'Не согласны с постом — открываете спор, решает модератор.' },
];

function Steps() {
  return (
    <section className="home-row" aria-labelledby="steps-title">
      <h2 id="steps-title" className="home-row__title">
        Как проходит сделка
      </h2>
      <ol className="home-steps">
        {STEPS.map((step) => (
          <li key={step.title} className="home-steps__item">
            <h3>{step.title}</h3>
            <p>{step.text}</p>
          </li>
        ))}
      </ol>
    </section>
  );
}

function Audiences() {
  return (
    <section className="home-row" aria-labelledby="audiences-title">
      <h2 id="audiences-title" className="home-row__title">
        Кому подходит
      </h2>
      <div className="home-audiences">
        <div className="home-audience">
          <h3>Компаниям</h3>
          <ul>
            <li>Блогеры Telegram, Instagram, TikTok и YouTube в одном каталоге.</li>
            <li>Охваты с пометкой, проверены они модератором или указаны со слов блогера.</li>
            <li>Деньги возвращаются, если блогер не ответил, отказался или спор решён в вашу пользу.</li>
          </ul>
          <Link className="btn btn--secondary" to="/register?as=company">
            <span className="btn__label">Зарегистрировать компанию</span>
          </Link>
        </div>
        <div className="home-audience">
          <h3>Блогерам</h3>
          <ul>
            <li>Заказы приходят с готовой задачей и оплатой — без переписки о предоплате.</li>
            <li>Вы сами задаёте цены по форматам и дни, когда готовы выпустить рекламу.</li>
            <li>Деньги выводятся на банковский счёт.</li>
          </ul>
          <Link className="btn btn--secondary" to="/register?as=blogger">
            <span className="btn__label">Стать блогером на площадке</span>
          </Link>
        </div>
      </div>
    </section>
  );
}

/** Несколько блогеров из настоящего каталога; каталог пуст или не ответил — раздела нет. */
function Featured() {
  const back = useBackState('Главная');
  const page = useQuery({ queryKey: catalogKeys.search(FEATURED), queryFn: ({ signal }) => catalogApi.search(FEATURED, signal), staleTime: 60_000 });
  if (!page.data || page.data.items.length === 0) return null;

  return (
    <section className="home-row" aria-labelledby="featured-title">
      <h2 id="featured-title" className="home-row__title">
        Сейчас в каталоге
      </h2>
      <div className="home-featured">
        <ol className="home-featured__list">
          {page.data.items.map((item) => (
            <li key={item.profileId}>
              <BloggerRow
                blogger={toSummary(item)}
                headingLevel={3}
                action={
                  <Link className="btn btn--secondary" to={`/bloggers/${item.profileId}`} state={back} aria-label={`Профиль: @${item.channel.handle}`}>
                    <span className="btn__label">Профиль</span>
                  </Link>
                }
              />
            </li>
          ))}
        </ol>
        <Link className="home-featured__all" to="/catalog">
          Весь каталог
        </Link>
      </div>
    </section>
  );
}

const GUARANTEES = [
  { icon: ShieldCheck, title: 'Безопасная сделка', text: 'Деньги у площадки, пока вы не подтвердили пост.' },
  { icon: FileCheck2, title: 'Чеки на каждую оплату', text: 'Электронный чек Payme или Click — для бухгалтерии.' },
  { icon: BadgeCheck, title: 'Проверка аккаунтов', text: 'Модератор подтверждает, что аккаунт принадлежит блогеру.' },
  { icon: Megaphone, title: 'Пометка «Реклама»', text: 'Напоминаем блогеру отметить публикацию, как требует закон.' },
];

function Guarantees() {
  return (
    <section className="home-row" aria-labelledby="guarantees-title">
      <h2 id="guarantees-title" className="home-row__title">
        Что берём на себя
      </h2>
      <ul className="home-guarantees">
        {GUARANTEES.map(({ icon: Icon, title, text }) => (
          <li key={title}>
            <Icon size={22} strokeWidth={1.75} aria-hidden="true" />
            <div>
              <h3>{title}</h3>
              <p>{text}</p>
            </div>
          </li>
        ))}
      </ul>
    </section>
  );
}
