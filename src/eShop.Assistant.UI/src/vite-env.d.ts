interface ImportMetaEnv {
  readonly VITE_IDENTITY_URL?: string
  readonly VITE_ASSISTANT_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
