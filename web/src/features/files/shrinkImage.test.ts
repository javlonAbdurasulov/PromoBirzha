import { shrinkImage } from './shrinkImage';

describe('фото уменьшается перед загрузкой', () => {
  const big = new File([new Uint8Array(400_000)], 'IMG_0001.JPG', { type: 'image/jpeg' });

  afterEach(() => vi.unstubAllGlobals());

  it('аватар — до 512 px по длинной стороне и в WebP', async () => {
    const drawn: number[][] = [];
    vi.stubGlobal('createImageBitmap', async () => ({ width: 4000, height: 3000, close: () => undefined }));
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue({
      drawImage: (_: unknown, x: number, y: number, w: number, h: number) => drawn.push([x, y, w, h]),
    } as unknown as CanvasRenderingContext2D);
    vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation((callback) =>
      callback(new Blob([new Uint8Array(20_000)], { type: 'image/webp' })),
    );

    const result = await shrinkImage('avatar', big);

    expect(drawn).toEqual([[0, 0, 512, 384]]);
    expect(result.type).toBe('image/webp');
    expect(result.name).toBe('IMG_0001.webp');
    expect(result.size).toBe(20_000);
  });

  it('скриншоты статистики и браузер без нужных возможностей — исходный файл', async () => {
    expect(await shrinkImage('statsProof', big)).toBe(big);
    vi.stubGlobal('createImageBitmap', undefined);
    expect(await shrinkImage('avatar', big)).toBe(big);
  });
});
