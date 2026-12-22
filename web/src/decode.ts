import {
  BarcodeFormat,
  BinaryBitmap,
  DecodeHintType,
  HybridBinarizer,
  MultiFormatReader,
  RGBLuminanceSource,
} from '@zxing/library'

const reader = new MultiFormatReader()
reader.setHints(
  new Map([
    [
      DecodeHintType.POSSIBLE_FORMATS,
      [
        BarcodeFormat.QR_CODE,
        BarcodeFormat.CODE_128,
        BarcodeFormat.CODE_39,
        BarcodeFormat.EAN_13,
        BarcodeFormat.DATA_MATRIX,
      ],
    ],
  ]),
)
export function decode(frame: ImageData) {
  const { width, height, data } = frame
  const pixels = new Uint8ClampedArray(width * height)
  for (let i = 0; i < pixels.length; i++) {
    const n = i * 4
    pixels[i] = (data[n] + 2 * data[n + 1] + data[n + 2]) >> 2
  }
  try {
    return reader
      .decodeWithState(
        new BinaryBitmap(
          new HybridBinarizer(new RGBLuminanceSource(pixels, width, height)),
        ),
      )
      .getText()
      .trim()
  } catch {
    return ''
  }
}
