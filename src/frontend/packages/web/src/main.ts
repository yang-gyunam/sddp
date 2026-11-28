import { mount } from 'svelte';
import './app.css';
import App from './App.svelte';
import { editionReady } from './edition';

const mountApp = () =>
  mount(App, {
    target: document.getElementById('app')!,
  });

// Mount after the edition has filled its slots: shared components read them when created. If the
// edition fails to load, the app still mounts with the shared behaviour and the error propagates.
const app = editionReady.then(mountApp, (error: unknown) => {
  mountApp();
  throw error;
});

export default app;
