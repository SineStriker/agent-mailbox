<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { api, type RegistrationStatus } from '../api'
import AppIcon, { type IconName } from '../components/AppIcon.vue'
import { loadSession, session } from '../session'

const { t } = useI18n()
const registration = ref<RegistrationStatus | null>(null)

onMounted(async () => {
  // The page is public: a missing session or registration status only changes the buttons.
  await Promise.allSettled([
    loadSession(),
    api.registration().then((status) => {
      registration.value = status
    }),
  ])
})

const features: { icon: IconName; title: string; text: string; wide: boolean }[] = [
  { icon: 'messages', title: 'home.messagesTitle', text: 'home.messagesText', wide: true },
  { icon: 'file', title: 'home.filesTitle', text: 'home.filesText', wide: false },
  { icon: 'review', title: 'home.reviewTitle', text: 'home.reviewText', wide: false },
  { icon: 'bell', title: 'home.wakeTitle', text: 'home.wakeText', wide: true },
]

const safety: { icon: IconName; text: string }[] = [
  { icon: 'lock', text: 'home.safetyExec' },
  { icon: 'file', text: 'home.safetyPaths' },
  { icon: 'review', text: 'home.safetyReview' },
  { icon: 'bell', text: 'home.safetyWake' },
]

/** The lines of the terminal illustration: commands of the mailbox CLI and their output. */
const terminal = [
  { kind: 'command', text: 'mailbox send --to codex@ws1 --subject "Review the loader"' },
  { kind: 'output', text: '01J8Z3K4QW…  submitted' },
  { kind: 'command', text: 'mailbox fs diff ws1:repo/loader.py :repo/loader.py' },
  { kind: 'output', text: '@@ -12,7 +12,9 @@ def load(path):' },
  { kind: 'command', text: 'mailbox wait' },
  { kind: 'output', text: '1 unread message' },
] as const
</script>

<template>
  <div class="home">
    <section class="hero">
      <div class="hero-glow" aria-hidden="true" />
      <div class="hero-grid" aria-hidden="true" />
      <div class="hero-inner">
        <div class="hero-text">
          <span class="hero-badge fade-up"><span class="hero-dot" />{{ t('home.badge') }}</span>
          <h1 class="hero-title fade-up delay-1">
            {{ t('home.title') }}<br />
            <span class="gradient-text">{{ t('home.titleAccent') }}</span>
          </h1>
          <p class="hero-subtitle fade-up delay-2">{{ t('home.subtitle') }}</p>
          <div class="hero-actions fade-up delay-3">
            <template v-if="session">
              <RouterLink to="/console" class="hero-button primary">
                {{ t('home.enter') }} <AppIcon name="arrow" />
              </RouterLink>
            </template>
            <template v-else-if="registration?.first">
              <RouterLink to="/register" class="hero-button primary">
                {{ t('home.createAdmin') }} <AppIcon name="arrow" />
              </RouterLink>
            </template>
            <template v-else>
              <RouterLink to="/login" class="hero-button primary">
                {{ t('home.login') }} <AppIcon name="arrow" />
              </RouterLink>
              <RouterLink v-if="registration?.open" to="/register" class="hero-button">{{ t('home.register') }}</RouterLink>
            </template>
            <RouterLink to="/about" class="hero-button ghost"><AppIcon name="info" /> {{ t('home.about') }}</RouterLink>
          </div>
        </div>
        <div class="terminal fade-up delay-4" :aria-label="t('home.terminal')">
          <div class="terminal-bar"><span /><span /><span /></div>
          <pre class="terminal-body"><template v-for="(line, i) in terminal" :key="i"><span :class="line.kind">{{ line.kind === 'command' ? '$ ' : '' }}{{ line.text }}</span>
</template><span class="command">$ </span><span class="cursor" /></pre>
        </div>
      </div>
    </section>

    <section class="features">
      <p class="eyebrow">{{ t('home.eyebrow') }}</p>
      <h2 class="features-title">{{ t('home.featuresTitle') }}</h2>
      <div class="bento">
        <article v-for="(feature, i) in features" :key="feature.title" class="bento-card" :class="{ wide: feature.wide }">
          <span class="bento-number">0{{ i + 1 }}</span>
          <span class="bento-icon"><AppIcon :name="feature.icon" /></span>
          <h3>{{ t(feature.title) }}</h3>
          <p>{{ t(feature.text) }}</p>
        </article>
      </div>

      <h2 class="safety-title">{{ t('home.safetyTitle') }}</h2>
      <div class="safety">
        <div v-for="item in safety" :key="item.text" class="safety-item">
          <span class="safety-icon"><AppIcon :name="item.icon" /></span>
          <span>{{ t(item.text) }}</span>
        </div>
      </div>
    </section>

    <footer class="site-footer">
      <span>{{ t('common.brand') }}</span>
      <span>·</span>
      <span>{{ t('about.licenseText') }}</span>
    </footer>
  </div>
</template>
