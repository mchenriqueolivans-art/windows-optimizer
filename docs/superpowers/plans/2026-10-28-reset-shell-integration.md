# RESET Shell Integration Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Integrar Otimizar, Modo de Jogo, Anti-Cheat e Defender no primeiro nivel da sidebar real do RESET.

**Architecture:** Preservar o shell WPF e o `ShowPage` existentes. Novos `RadioButton` usam o mesmo `NavItem`; novas paginas usam `CardBorder`, `H1`, `Sub` e os mesmos recursos de tema.

**Tech Stack:** C# 12, .NET 8, WPF.

**Spec:** `docs/superpowers/specs/2026-10-28-reset-shell-integration-design.md`

## Global Constraints

- Nao alterar os repositorios de origem.
- Nao redesenhar a Visao geral.
- Nao rotular placeholder como funcionalidade pronta.
- Manter todas as paginas existentes acessiveis durante a migracao.

## Review Focus

- Uma pagina deve ficar visivel por vez.
- Otimizar deve continuar chamando `InitOptimize()`.
- A sidebar deve continuar rolavel em 1366x768.
- Entradas novas nao podem alterar configuracoes do Windows ao abrir.
- Defender deve permanecer informativo ate o usuario definir a funcao.

---

### Task 1: Consolidar a copia integral do RESET

- [ ] Verificar build da copia com identidade independente.
- [ ] Registrar a base completa em Git sem alterar os repositorios originais.

### Task 2: Integrar navegacao de primeiro nivel

- [ ] Adicionar Otimizar, Modo de Jogo, Anti-Cheat e Defender antes dos grupos avancados.
- [ ] Adicionar as tres novas paginas usando componentes visuais do RESET.
- [ ] Incluir as paginas em `ShowPage` e preservar `InitOptimize()`.
- [ ] Compilar, abrir e navegar visualmente pelas quatro entradas.

