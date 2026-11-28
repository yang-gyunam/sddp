// @sddp/activities/artifact - Artifact Activity
//
// Structure:
//   artifact/
//   ├── types/           # Type definitions
//   ├── stores/          # State management
//   └── components/      # Reusable components
//       ├── idioms/      # Composite components
//       └── sections/    # Page sections (used by the project Artifacts tab)
//
// Capabilities:
// - Track generated code artifacts
// - Detect modified files
// - Trace from Spec to Artifact
// - Support regeneration

// Types
export * from './types';

// Stores
export * from './stores';

// Services (explicit to avoid naming collisions with wildcard re-exports)
export {
  resetArtifactService,
  createArtifactService,
  getArtifactService,
  ArtifactService,
} from './services';

// Components (sections only; idioms are internal — avoids name collision with types)
export * from './components/sections';
