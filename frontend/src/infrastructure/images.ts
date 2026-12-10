// Phone photos are often 10–20 MB, over the server's 10 MB per image. Kestrel then answers before the upload ends and the
// browser sees a cut connection, not the error, so photos are shrunk here first: upright, as JPEG, longest side at most maxSide.
export const MAX_UPLOAD_BYTES = 10 * 1024 * 1024;
const KEEP_BELOW_BYTES = 3 * 1024 * 1024;

export async function fitImage(file: File, maxSide: number): Promise<File> {
  let bitmap: ImageBitmap;
  try { bitmap = await createImageBitmap(file, { imageOrientation: "from-image" }); }
  catch {
    // Not decodable here (HEIC on some browsers): the server decides, unless it is certain to be refused for its size.
    if (file.size > MAX_UPLOAD_BYTES) throw new Error(`Ảnh ${file.name} quá lớn (tối đa 10 MB) và trình duyệt không thu nhỏ được. Chụp lại ở định dạng JPG.`);
    return file;
  }
  try {
    const longest = Math.max(bitmap.width, bitmap.height);
    if (longest <= maxSide && file.size <= KEEP_BELOW_BYTES) return file;
    const scale = Math.min(1, maxSide / longest);
    const canvas = Object.assign(document.createElement("canvas"), { width: Math.round(bitmap.width * scale), height: Math.round(bitmap.height * scale) });
    canvas.getContext("2d")!.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    const blob = await new Promise<Blob>((resolve, reject) =>
      canvas.toBlob(value => value ? resolve(value) : reject(new Error(`Không đọc được ảnh ${file.name}.`)), "image/jpeg", 0.92));
    return new File([blob], file.name.replace(/\.[^.]*$/, "") + ".jpg", { type: "image/jpeg" });
  } finally { bitmap.close(); }
}
