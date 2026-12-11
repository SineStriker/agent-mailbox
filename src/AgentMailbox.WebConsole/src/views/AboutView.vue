<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const { t } = useI18n()

const components = [
  { name: 'mailbox-hub', text: 'about.hub' },
  { name: 'mailboxd', text: 'about.daemon' },
  { name: 'mailbox', text: 'about.cli' },
]
</script>

<template>
  <main class="layout-main about">
    <h1 class="page-title">{{ t('about.title') }}</h1>
    <p class="about-text">{{ t('about.text') }}</p>
    <h2 class="section-title">{{ t('about.components') }}</h2>
    <el-descriptions :column="1" border>
      <el-descriptions-item v-for="item in components" :key="item.name" :label="item.name">
        {{ t(item.text) }}
      </el-descriptions-item>
    </el-descriptions>
    <h2 class="section-title">{{ t('about.license') }}</h2>
    <p class="about-text">{{ t('about.licenseText') }}</p>
  </main>
</template>
