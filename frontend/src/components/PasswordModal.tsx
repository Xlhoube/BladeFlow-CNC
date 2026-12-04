import React, { useEffect, useRef, useState } from 'react';
import { Lock, X } from 'lucide-react';

interface PasswordModalProps {
  title?: string;
  subtitle?: string;
  onUnlock: (password: string) => Promise<{ unlocked: boolean; error?: string }>;
  onClose: () => void;
}

export const PasswordModal: React.FC<PasswordModalProps> = ({
  title = 'Acesso Técnico — Palavra-passe',
  subtitle = 'Introduza a palavra-passe para aceder à biblioteca de máquinas e opções técnicas.',
  onUnlock,
  onClose,
}) => {
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const inputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!password.trim()) {
      setError('Introduza a palavra-passe.');
      return;
    }

    setBusy(true);
    setError(null);
    try {
      const res = await onUnlock(password);
      if (!res.unlocked) {
        setError(res.error || 'Palavra-passe incorrecta.');
        inputRef.current?.select();
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Erro ao validar palavra-passe.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <form
        onSubmit={handleSubmit}
        className="w-full max-w-md bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl overflow-hidden"
      >
        <div className="px-5 py-4 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-lg bg-amber-500/15 border border-amber-500/40 flex items-center justify-center text-amber-400">
              <Lock size={16} />
            </div>
            <div>
              <h2 className="text-sm font-bold text-slate-100">{title}</h2>
              <p className="text-[11px] text-slate-400 mt-0.5">Protecção de configuração</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-md text-slate-400 hover:text-white hover:bg-[#1e293b] transition"
            title="Fechar"
          >
            <X size={16} />
          </button>
        </div>

        <div className="p-5 space-y-3">
          <p className="text-xs text-slate-300 leading-relaxed">{subtitle}</p>

          <div>
            <label className="block text-[11px] font-medium text-slate-400 mb-1">
              Palavra-passe
            </label>
            <input
              ref={inputRef}
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              placeholder="Introduza a palavra-passe"
              className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-3 py-2 text-sm text-slate-100 focus:outline-none focus:border-amber-400"
            />
          </div>

          {error && (
            <div className="text-xs text-red-300 bg-red-500/10 border border-red-500/35 rounded-md px-3 py-2">
              {error}
            </div>
          )}
        </div>

        <div className="px-5 py-3 bg-[#0e1420] border-t border-[#263248] flex items-center justify-end gap-2">
          <button
            type="button"
            onClick={onClose}
            className="bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-3.5 py-1.5 rounded-md transition"
          >
            Cancelar
          </button>
          <button
            type="submit"
            disabled={busy}
            className="bg-amber-600 hover:bg-amber-500 disabled:opacity-50 text-white text-xs font-semibold px-4 py-1.5 rounded-md transition"
          >
            {busy ? 'A validar...' : 'Desbloquear'}
          </button>
        </div>
      </form>
    </div>
  );
};
