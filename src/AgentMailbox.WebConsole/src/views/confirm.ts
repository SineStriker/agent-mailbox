import { ElMessage, ElMessageBox } from 'element-plus'

import { api, ApiError } from '../api'
import { errorText } from '../format'
import { i18n } from '../i18n'

/**
 * Asks for the password of the current user and confirms it with the hub, see docs/Review.md section 8.1.
 * Asks again after a wrong password. Returns false if the user cancels or the hub locks the account.
 */
export async function confirmPassword(): Promise<boolean> {
  const t = i18n.global.t
  for (;;) {
    let password: string
    try {
      const result = await ElMessageBox.prompt(t('confirm.message'), t('confirm.title'), {
        inputType: 'password',
        inputPlaceholder: t('common.password'),
        confirmButtonText: t('confirm.submit'),
        cancelButtonText: t('common.cancel'),
      })
      password = (result as { value?: string }).value ?? ''
    } catch {
      return false
    }
    try {
      await api.confirm(password)
      return true
    } catch (e) {
      // A wrong password returns unauthorized; the session itself remains valid.
      const wrong = e instanceof ApiError && e.code === 'unauthorized'
      ElMessage.error(wrong ? t('confirm.wrong') : errorText(e))
      if (!wrong) {
        return false
      }
    }
  }
}

/**
 * Asks for the password of the current user before an administration action, see docs/Review.md section 8.1.
 * Returns the password, or null if the user cancels. The hub verifies the password with the action itself.
 */
export async function askPassword(message: string): Promise<string | null> {
  const t = i18n.global.t
  try {
    const result = await ElMessageBox.prompt(message, t('common.confirm'), {
      type: 'warning',
      inputType: 'password',
      inputPlaceholder: t('admin.password'),
      inputValidator: (value: string) => value !== '',
      inputErrorMessage: t('admin.passwordRequired'),
      confirmButtonText: t('confirm.submit'),
      cancelButtonText: t('common.cancel'),
    })
    return (result as { value?: string }).value ?? null
  } catch {
    return null
  }
}
