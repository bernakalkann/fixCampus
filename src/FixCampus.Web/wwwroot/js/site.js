// Only show known messages. A proxy or a login redirect may return HTML instead of JSON.
async function loadCampusJson(url, isValid) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 15000);
    const invalid = 'Sunucudan geçerli bilgi alınamadı. Tekrar deneyin.';
    try {
        const response = await fetch(url, {
            cache: 'no-store', signal: controller.signal,
            headers: { Accept: 'application/json', 'X-Requested-With': 'XMLHttpRequest' }
        });
        const status = response.redirected ? 401 : response.status;
        if (response.redirected || !response.ok) {
            const messages = {
                400: 'İstek geçersiz. Seçiminizi kontrol edip tekrar deneyin.',
                401: 'Oturumunuz sona ermiş olabilir. Giriş yapıp tekrar deneyin.',
                403: 'Bu bilgiyi görüntüleme yetkiniz yok. Hesabınızı kontrol edin.',
                404: 'İstenen kayıt bulunamadı. Bağlantıyı kontrol edin.',
                429: 'Çok fazla istek gönderildi. Bir süre bekleyip tekrar deneyin.'
            };
            return { status, error: messages[status] || 'Hizmete şu anda ulaşılamıyor. Biraz sonra tekrar deneyin.' };
        }
        if (!response.headers.get('content-type')?.toLowerCase().startsWith('application/json'))
            return { error: invalid };
        const data = await response.json();
        return isValid(data) ? { data } : { error: invalid };
    } catch (error) {
        if (controller.signal.aborted) return { error: 'İstek zaman aşımına uğradı. Tekrar deneyin.' };
        if (error instanceof SyntaxError) return { error: invalid };
        return { error: 'Sunucuya bağlanılamadı. İnternet bağlantınızı kontrol edip tekrar deneyin.' };
    } finally {
        clearTimeout(timer);
    }
}
