<script setup lang="ts">
import { useI18n } from 'vue-i18n'

import { type Locale, locales, setLocale } from './i18n'

const { t, locale } = useI18n()
</script>

<template>
  <el-select
    :model-value="locale"
    :aria-label="t('common.language')"
    size="small"
    class="locale-select"
    @update:model-value="(value: Locale) => setLocale(value)"
  >
    <el-option v-for="item in locales" :key="item.id" :label="item.name" :value="item.id" />
  </el-select>
</template>
