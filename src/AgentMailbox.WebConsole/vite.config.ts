/// <reference types="vitest/config" />
import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// The build output is served by mailbox-hub from its wwwroot directory, see docs/Design.md section 12.
// During development, the Vite server forwards API requests to a hub at MAILBOX_HUB_URL.
const hubUrl = process.env.MAILBOX_HUB_URL ?? 'http://127.0.0.1:8080'

export default defineConfig({
  plugins: [vue()],
  build: {
    outDir: '../AgentMailbox.Hub/wwwroot',
    emptyOutDir: true,
    // Element Plus and vue-i18n form most of the single bundle; the hub serves it compressed.
    chunkSizeWarningLimit: 700,
  },
  server: {
    proxy: {
      '/api': { target: hubUrl, changeOrigin: false },
    },
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
})
