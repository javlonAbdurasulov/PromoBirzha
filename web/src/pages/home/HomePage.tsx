import { useQuery } from '@tanstack/react-query';
import { BadgeCheck, FileCheck2, Megaphone, Search, ShieldCheck } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router';
import { BloggerRow } from '@/entities';
import { PageLoader } from '@/app/guards';
import { catalogApi, catalogKeys, toSummary } from '@/features/catalog/catalogApi';
import { PLATFORMS, type CatalogApiQuery } from '@/features/catalog/catalogFilters';
import { TOPICS } from '@/features/catalog/topics';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { ProfileLink } from '@/features/profile/ProfileLink';
import { Picks, PopularTopics, SiteCounters } from './Picks';
import { useSession } from '@/shared/auth';
import type { PlatformCode, TopicCode } from '@/shared/api/types';
import { parseDateOnly, toDateOnly, todayInTashkent } from '@/shared/lib/date';
import { Select, useBackState } from '@/shared/ui';
import { useScrollToTop } from '@/shared/lib/useScrollToTop';
import './home.css';

const NB = ' ';
const FEATURED: CatalogApiQuery = { platform: 'telegram', format: 'post', pageSize: '4' };
/** Сколько тематик видно сразу; остальные — по кнопке. */
const TOPICS_SHOWN = 10;

/**
 * Главная сайта — одна для всех: поиск по тематикам, подборки, как это работает.
 * Вошедший попадает сюда по названию сайта в шапке; в кабинет — через аватар или меню аккаунта.
 * Блоки с регистрацией вошедшему не показываем.
 */
export function HomePage() {
  useScrollToTop();
  const session = useSession();
  if (session.status === 'loading') return <PageLoader />;
  return <Landing guest={session.status === 'anonymous'} />;
}

function Landing({ guest }: { guest: boolean }) {
  const [week] = useState(weekAhead);
  return (
    <div className="home">
      <Hero />
      <SiteCounters />
      <Picks freeWeek={week} />
      <Featured />
      <Steps />
      {guest && <Audiences />}
      <Guarantees />
      <Closing guest={guest} />
    </div>
  );
}

/** Ссылка в каталог с фильтрами — тот же адрес, что каталог пишет сам (features/catalog/catalogFilters). */
function catalogLink(params: Record<string, string>): string {
  const query = new URLSearchParams(Object.entries(params).filter(([, value]) => value !== '')).toString();
  return query ? `/catalog?${query}` : '/catalog';
}

function weekAhead(): { from: string; to: string } {
  const from = todayInTashkent();
  const end = parseDateOnly(from);
  end.setDate(end.getDate() + 6);
  return { from, to: toDateOnly(end) };
}

/** Первый экран как у больших бирж: обещание, в центре поиск «площадка + тематика», под ним быстрые подборки и тематики. */
function Hero() {
  const navigate = useNavigate();
  const [platform, setPlatform] = useState<PlatformCode>('telegram');
  const [topic, setTopic] = useState<TopicCode | ''>('');
  const [allTopics, setAllTopics] = useState(false);
  const [week] = useState(weekAhead);

  const search = (event: FormEvent) => {
    event.preventDefault();
    void navigate(catalogLink({ platform: platform === 'telegram' ? '' : platform, topic }));
  };

  const quick = [
    { label: 'Telegram-каналы', to: '/catalog' },
    { label: 'Instagram', to: catalogLink({ platform: 'instagram' }) },
    { label: 'Ташкент', to: catalogLink({ city: 'Ташкент' }) },
    { label: 'Свободны на этой неделе', to: catalogLink({ freeFrom: week.from, freeTo: week.to }) },
    { label: `До${NB}500${NB}000${NB}сум`, to: catalogLink({ maxPrice: '500000', sort: 'priceAsc' }) },
    { label: 'Только подтверждённые', to: catalogLink({ verifiedOnly: 'true' }) },
  ];
  const topics = allTopics ? TOPICS : TOPICS.slice(0, TOPICS_SHOWN);

  return (
    <section className="home-hero" aria-labelledby="home-title">
      <h1 id="home-title" className="home-hero__title">
        {`Реклама у${NB}блогеров Узбекистана с${NB}оплатой после выхода поста`}
      </h1>
      <p className="home-hero__lead">
        {`Найдите блогера, отправьте заявку — деньги ждут на${NB}площадке и${NB}уходят блогеру, только когда реклама вышла.`}
      </p>

      <form className="home-search" role="search" aria-label="Поиск блогеров" onSubmit={search}>
        <Select
          label="Площадка"
          className="home-search__field"
          value={platform}
          options={PLATFORMS.map((code) => ({ value: code, label: PLATFORM_LABEL[code] }))}
          onChange={(event) => setPlatform(event.target.value as PlatformCode)}
        />
        <Select
          label="Тематика"
          className="home-search__field"
          value={topic}
          options={[{ value: '', label: 'Любая' }, ...TOPICS.map((t) => ({ value: t.code, label: t.label }))]}
          onChange={(event) => setTopic(event.target.value as TopicCode | '')}
        />
        <button type="submit" className="btn btn--primary home-search__submit">
          <Search size={18} strokeWidth={2} aria-hidden="true" />
          <span className="btn__label">Найти блогеров</span>
        </button>
      </form>

      <nav className="home-quick" aria-label="Быстрый подбор">
        <ul>
          {quick.map((item) => (
            <li key={item.label}>
              <Link className="home-quick__link" to={item.to}>
                {item.label}
              </Link>
            </li>
          ))}
        </ul>
      </nav>

      <div className="home-topics">
        <h2 className="home-topics__title" id="topics-title">
          Тематики
        </h2>
        <ul className="home-topics__list" aria-labelledby="topics-title">
          {topics.map(({ code, label, icon: Icon }) => (
            <li key={code}>
              <Link className="home-topic" to={catalogLink({ topic: code })}>
                <Icon size={20} strokeWidth={1.75} aria-hidden="true" />
                <span>{label}</span>
              </Link>
            </li>
          ))}
        </ul>
        <button type="button" className="home-topics__more" aria-expanded={allTopics} onClick={() => setAllTopics((open) => !open)}>
          {allTopics ? 'Свернуть' : `Все тематики (${TOPICS.length})`}
        </button>
        <PopularTopics linkFor={(code) => catalogLink({ topic: code })} />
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
                  <ProfileLink className="btn btn--secondary" profileId={item.profileId} state={back} aria-label={`Профиль: @${item.channel.handle}`}>
                    <span className="btn__label">Профиль</span>
                  </ProfileLink>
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

const STEPS = [
  { title: 'Находите блогера', text: 'Подписчики и просмотры с пометкой, кто их проверил, цена формата и свободные дни.' },
  { title: 'Отправляете заявку', text: 'Что рекламируете и задача. Денег за заявку не берём.' },
  { title: 'Блогер принял — деньги в эскроу', text: 'Сумма замораживается на площадке и ждёт выхода рекламы.' },
  { title: 'Реклама вышла — блогер получает деньги', text: 'Не согласны с постом — открываете спор, решает модератор.' },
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
            <li>Заявки приходят с готовой задачей, деньги замораживаются, как только вы приняли заявку.</li>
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

const GUARANTEES = [
  { icon: ShieldCheck, title: 'Безопасная сделка', text: 'Деньги у площадки, пока реклама не вышла.' },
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

function Closing({ guest }: { guest: boolean }) {
  return (
    <section className="home-closing" aria-labelledby="closing-title">
      <h2 id="closing-title" className="home-closing__title">
        {`Первая заявка блогеру — за${NB}пару минут`}
      </h2>
      <p className="home-closing__lead">
        {guest
          ? 'Регистрация бесплатная. Деньги замораживаются, только когда блогер принял заявку.'
          : 'Деньги замораживаются, только когда блогер принял заявку.'}
      </p>
      <div className="home-closing__actions">
        <Link className="btn btn--primary" to="/catalog">
          <span className="btn__label">Найти блогера</span>
        </Link>
        {guest && (
          <Link className="btn btn--secondary" to="/register?as=blogger">
            <span className="btn__label">Я блогер</span>
          </Link>
        )}
      </div>
    </section>
  );
}
