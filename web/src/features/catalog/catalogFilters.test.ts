import { activeFilterCount, clearFilters, readFilters, toApiQuery, writeFilters } from './catalogFilters';

describe('фильтры каталога в адресе', () => {
  it('пустой адрес — умолчания', () => {
    const filters = readFilters(new URLSearchParams());
    expect(filters).toMatchObject({ platform: 'telegram', format: null, sort: 'recommended', page: 1, verifiedOnly: false });
    expect(writeFilters(filters).toString()).toBe('');
  });

  it('туда и обратно без потерь', () => {
    const url = 'platform=instagram&format=story&q=кафе&topic=food&city=Ташкент&minViews=5000&maxPrice=1500000&freeFrom=2026-12-10&verifiedOnly=true&sort=priceAsc&page=3';
    const filters = readFilters(new URLSearchParams(url));
    expect(readFilters(writeFilters(filters))).toEqual(filters);
  });

  it('мусор в ссылке заменяется умолчаниями, а не ломает страницу', () => {
    const filters = readFilters(new URLSearchParams('platform=vk&format=reel&topic=cooking&minViews=12k&freeFrom=10.12.2026&sort=cheap&page=999'));
    expect(filters).toMatchObject({ platform: 'telegram', format: null, topic: '', minViews: '', freeFrom: '', sort: 'recommended', page: 1 });
  });

  it('цена из сумов в минимальные единицы, пустые фильтры не отправляются', () => {
    const query = toApiQuery(readFilters(new URLSearchParams('maxPrice=1500000&q=%20%20')));
    expect(query).toEqual({ platform: 'telegram', pageSize: '20', maxPrice: '150000000' });
  });

  it('сброс оставляет площадку, формат и порядок', () => {
    const filters = readFilters(new URLSearchParams('platform=youTube&format=video&sort=viewsDesc&q=авто&verifiedOnly=true&page=2'));
    expect(activeFilterCount(filters)).toBe(2);
    const cleared = clearFilters(filters);
    expect(activeFilterCount(cleared)).toBe(0);
    expect(writeFilters(cleared).toString()).toBe('platform=youTube&format=video&sort=viewsDesc');
  });

  it('тематика уходит в API и считается фильтром', () => {
    const filters = readFilters(new URLSearchParams('topic=realEstate'));
    expect(toApiQuery(filters)).toEqual({ platform: 'telegram', pageSize: '20', topic: 'realEstate' });
    expect(activeFilterCount(filters)).toBe(1);
    expect(clearFilters(filters).topic).toBe('');
  });
});
