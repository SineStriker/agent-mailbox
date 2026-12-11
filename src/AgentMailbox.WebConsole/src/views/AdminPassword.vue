<script setup lang="ts">
import { useI18n } from 'vue-i18n'

const password = defineModel<string>({ required: true })
const { t } = useI18n()
</script>

<template>
  <el-card shadow="never" class="stack">
    <el-form label-position="top" @submit.prevent>
      <el-form-item :label="t('admin.password')">
        <el-input v-model="password" type="password" show-password autocomplete="current-password" />
      </el-form-item>
    </el-form>
  </el-card>
</template>
