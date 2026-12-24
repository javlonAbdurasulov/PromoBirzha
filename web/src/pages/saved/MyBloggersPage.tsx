import { useQuery } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router';
import { BloggerRow, type BloggerSummary } from '@/entities';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { ProfileLink } from '@/features/profile/ProfileLink';
import { priceTerms } from '@/features/profile/stats';
import { readTrust } from '@/features/reviews/reviewsApi';
import { repeatLink, savedApi, savedKeys } from '@/features/saved/savedApi';
import { SaveButton } from '@/features/saved/SaveButton';
import { taskDay } from '@/features/tasks/taskText';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { MyBlogger } from '@/shared/api/types';
import { plural } from '@/shared/lib/format';
import { EmptyState, ErrorState, Skeleton, useBackState } from '@/shared/ui';
import '../catalog/catalog.css';
import '../tasks/tasks.css';

const TOGETHER = { one: 'сделка с вами', few: 'сделки с вами', many: 'сделок с вами' };

const nameOf = (blogger: MyBlogger) => (blogger.channel ? `@${blogger.channel.handle}` : blogger.displayName);

/** Та же строка, что в каталоге. Площадки здесь разные, поэтому площадка и формат написаны у цены. */
function toSummary(blogger: MyBlogger): BloggerSummary {
  const trust = readTrust(blogger.trust);
  const { channel, price } = blogger;
  return {
    id: blogger.profileId,
    name: nameOf(blogger),
    niche: blogger.niche,
    city: blogger.city,
    subscribers: toNumber(channel?.subscribers) ?? 0,
    avgViews: toNumber(channel?.averageViews),
    statsPeriodDays: toNumber(channel?.statsPeriodDays),
    verification: channel?.statsLevel ?? 'declared',
    ownershipVerified: channel?.ownershipVerified ?? false,
    rating: trust.rating === null ? null : { value: trust.rating, reviews: trust.reviews },
    dealsCount: trust.deals,
    price: price?.price ?? null,
    priceTerms: channel && price ? `${PLATFORM_LABEL[channel.platform]}: ${priceTerms(channel.platform, price)}` : null,
    nearestFreeDate: blogger.nextFreeDate,
    avatarUrl: blogger.avatarUrl,
  };
}

function togetherText(blogger: MyBlogger): string | undefined {
  const deals = toNumber(blogger.dealsTogether) ?? 0;
  if (deals === 0) return undefined;
  return `${plural(deals, TOGETHER)}${blogger.lastOrderOn ? `, последняя — ${taskDay(blogger.lastOrderOn)}` : ''}`;
}

/** «Мои блогеры»: избранные и те, кто уже выполнял заказы, — повторить заказ можно прямо отсюда (ADR 0037). */
export function MyBloggersPage() {
  const back = useBackState('Мои блогеры');
  const [params, setParams] = useSearchParams();
  const bloggers = useQuery({ queryKey: savedKeys.list, queryFn: savedApi.list });
  const saved = (bloggers.data ?? []).filter((blogger) => blogger.savedAt !== null);
  const worked = (bloggers.data ?? []).filter((blogger) => blogger.lastOrderId !== null);
  const asked = params.get('show');
  // Без выбора — избранные; их нет, а прошлые заказы есть — сразу те, с кем работали.
  const show = asked === 'worked' || asked === 'saved' ? asked : saved.length === 0 && worked.length > 0 ? 'worked' : 'saved';
  const list = show === 'worked' ? worked : saved;
  const choose = (next: 'saved' | 'worked') => setParams({ show: next }, { replace: true });

  return (
    <div className="page catalog">
      <header>
        <h1 className="page__title">Мои блогеры</h1>
        <p className="page__lead">Избранные и те, с кем вы уже работали. Список видите только вы.</p>
      </header>
      {bloggers.isPending && (
        <div className="catalog__list" aria-hidden="true">
          <Skeleton height={104} />
          <Skeleton height={104} />
        </div>
      )}
      {bloggers.isError && (
        <ErrorState
          error={bloggers.error instanceof ApiError ? bloggers.error : new ApiError('unexpected', 'Не удалось загрузить список.')}
          onRetry={() => void bloggers.refetch()}
        />
      )}
      {bloggers.isSuccess && (
        <>
          <div className="tasks__switch" role="group" aria-label="Кого показать">
            <button type="button" className="tasks__switch-item" aria-pressed={show === 'saved'} onClick={() => choose('saved')}>
              Избранные ({saved.length})
            </button>
            <button type="button" className="tasks__switch-item" aria-pressed={show === 'worked'} onClick={() => choose('worked')}>
              Уже работали ({worked.length})
            </button>
          </div>
          {list.length === 0 ? (
            <EmptyState
              title={show === 'saved' ? 'В избранном пока никого' : 'Выполненных заказов пока нет'}
              description={
                show === 'saved'
                  ? 'Нажмите на сердце у блогера в каталоге или в профиле — он появится здесь с ценой и свободной датой.'
                  : 'После первого выполненного заказа блогер появится здесь, и заказ можно будет повторить.'
              }
              action={
                <Link className="btn btn--primary" to="/catalog">
                  <span className="btn__label">К каталогу</span>
                </Link>
              }
            />
          ) : (
            <>
              <p className="catalog__legend">
                Цена — за самый дешёвый формат на показанной площадке. Просмотры — в среднем на одну публикацию за 30 дней; другой период указан рядом с цифрой.
              </p>
              <ul className="catalog__list" aria-label={show === 'saved' ? 'Избранные' : 'Уже работали'}>
                {list.map((blogger) => (
                  <li key={blogger.profileId}>
                    <BloggerRow
                      blogger={toSummary(blogger)}
                      headingLevel={2}
                      note={togetherText(blogger)}
                      action={
                        <span className="row-actions">
                          <SaveButton profileId={blogger.profileId} name={nameOf(blogger)} />
                          {blogger.lastOrderId && (
                            <Link className="btn btn--secondary" to={repeatLink(blogger.profileId, blogger.lastOrderId)} state={back} aria-label={`Повторить заказ: ${nameOf(blogger)}`}>
                              <span className="btn__label">Повторить</span>
                            </Link>
                          )}
                          <ProfileLink className="btn btn--secondary" profileId={blogger.profileId} state={back} aria-label={`Профиль: ${nameOf(blogger)}`}>
                            <span className="btn__label">Профиль</span>
                          </ProfileLink>
                        </span>
                      }
                    />
                  </li>
                ))}
              </ul>
            </>
          )}
        </>
      )}
    </div>
  );
}
