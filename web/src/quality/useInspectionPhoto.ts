import { ref, watch, type Ref } from 'vue';
import type { Row } from '../api';

export function useInspectionPhoto(
  form: Ref<Row>, modal: Ref<string>, encode: (file: File) => Promise<string>,
  onError: (error?: unknown) => void,
) {
  const loadingPhoto = ref(false);
  let request = 0;
  // Reopening a different batch of the same kind must also detach the old camera task.
  watch([form, modal, () => form.value.kind], () => {
    request++;
    loadingPhoto.value = false;
    if (modal.value === 'inspect' || modal.value === 'recheck') delete form.value.photo;
  }, { flush: 'sync' });

  async function photo(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const token = ++request;
    const target = form.value;
    delete target.photo;
    loadingPhoto.value = !!file;
    if (!file) return;
    onError();
    try {
      const value = await encode(file);
      if (token === request) target.photo = value;
    } catch (error) {
      if (token === request) {
        input.value = '';
        onError(error);
      }
    } finally {
      if (token === request) loadingPhoto.value = false;
    }
  }
  return { loadingPhoto, photo };
}
