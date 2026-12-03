import { sealEdition } from '@sddp/activities/edition';

// The Pro edition ships ./register.pro.ts; the Free edition does not, so the glob matches nothing
// and every slot keeps its shared behaviour. The registration is its own chunk, outside the
// startup bundle; main.ts mounts the app once it has run.
const registrations = Object.values(
  import.meta.glob<{ register: () => void }>('./register.pro.ts')
);

export const editionLabel = registrations.length > 0 ? 'PRO' : 'FREE';

export const editionReady: Promise<void> = Promise.all(
  registrations.map((load) => load().then((module) => module.register()))
).then(sealEdition, (error: unknown) => {
  // Seal anyway so the app runs with the shared behaviour; the rejection still reports the error.
  sealEdition();
  throw error;
});
