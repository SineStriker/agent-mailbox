import MarkdownIt from 'markdown-it'

/**
 * The Markdown renderer of message bodies, see docs/Review.md section 8.5. A body is untrusted input:
 * raw HTML is shown as text, only http and https links are rendered, and images are rendered as links so that
 * showing a message sends no request to an external address.
 */
const md = new MarkdownIt('default', { html: false, linkify: true, breaks: true })

md.validateLink = (url: string) => /^https?:\/\//i.test(url.trim())

md.renderer.rules.link_open = (tokens, index, options, _env, self) => {
  const token = tokens[index]!
  token.attrSet('target', '_blank')
  token.attrSet('rel', 'noopener noreferrer nofollow')
  return self.renderToken(tokens, index, options)
}

md.renderer.rules.image = (tokens, index) => {
  const token = tokens[index]!
  const src = String(token.attrGet('src') ?? '')
  const label = token.content.trim() === '' ? src : token.content
  return `<a href="${md.utils.escapeHtml(src)}" target="_blank" rel="noopener noreferrer nofollow">${md.utils.escapeHtml(label)}</a>`
}

/** Renders a message body as HTML that is safe to insert into the page. */
export function renderMarkdown(text: string): string {
  return md.render(text)
}
