import { acceptFor, checkFile, contentTypeOf, formatSize, kindOf, rulesText } from './filePolicy';

const file = (name: string, type: string, size: number) => ({ name, type, size });

describe('правила файлов', () => {
  it('тип берётся из браузера, а если его нет — по расширению', () => {
    expect(contentTypeOf({ name: 'a.png', type: 'image/png' })).toBe('image/png');
    expect(contentTypeOf({ name: 'photo.JPG', type: '' })).toBe('image/jpeg');
    expect(contentTypeOf({ name: 'scan.jpg', type: 'image/jpg' })).toBe('image/jpeg');
    expect(contentTypeOf({ name: 'README', type: '' })).toBe('');
    expect(kindOf('video/mp4')).toBe('video');
    expect(kindOf('application/pdf')).toBe('pdf');
  });

  it('пределы как на сервере: фото профиля 5 МБ, видео статистики 100 МБ, PDF только во вложениях', () => {
    expect(checkFile('avatar', file('me.png', 'image/png', 5 * 1024 * 1024))).toBeNull();
    expect(checkFile('avatar', file('me.png', 'image/png', 5 * 1024 * 1024 + 1))).toBe('«me.png» больше 5 МБ. Уменьшите файл и загрузите снова.');
    expect(checkFile('statsProof', file('screen.mp4', 'video/mp4', 90 * 1024 * 1024))).toBeNull();
    expect(checkFile('avatar', file('brief.pdf', 'application/pdf', 1000))).toMatch(/такой файл сюда не подходит/);
    expect(checkFile('chatAttachment', file('brief.pdf', 'application/pdf', 1000))).toBeNull();
    expect(checkFile('chatAttachment', file('empty.png', 'image/png', 0))).toBe('«empty.png» — пустой файл.');
  });

  it('подсказки: типы и размеры по-человечески', () => {
    expect(rulesText('avatar')).toBe('JPG, PNG или WebP до 5 МБ');
    expect(rulesText('statsProof')).toBe('JPG, PNG или WebP до 10 МБ, MP4 до 100 МБ');
    expect(acceptFor('chatAttachment')).toContain('application/pdf');
    expect(acceptFor('chatAttachment')).toContain('.pdf');
    expect(formatSize(2_516_582)).toBe('2,4 МБ');
    expect(formatSize(860_000)).toBe('840 КБ');
  });
});
