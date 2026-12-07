-- Turing Studio schema v2. Safe to re-run in the Supabase SQL editor.
-- Builds on the v1 blueprint (profiles, saved_machines, solver_runs) and adds
-- signup triggers, validation, and server-controlled XP/missions.

-- ───────── core tables (no-ops if v1 already created them) ─────────
create table if not exists public.profiles (
  id uuid primary key references auth.users(id) on delete cascade,
  display_name text not null default '',
  created_at timestamptz not null default now()
);
alter table public.profiles add column if not exists updated_at timestamptz not null default now();

create table if not exists public.saved_machines (
  id bigint generated always as identity primary key,
  user_id uuid not null references auth.users(id) on delete cascade,
  title text not null,
  description text not null default '',
  blank_symbol text not null default '_',
  initial_state text not null default 'q0',
  accept_state text not null default 'qAccept',
  reject_state text not null default 'qReject',
  sample_input text not null default '',
  definition_json jsonb not null,
  deleted_at timestamptz,
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now()
);

create table if not exists public.solver_runs (
  id bigint generated always as identity primary key,
  user_id uuid not null references auth.users(id) on delete cascade,
  solver_type text not null,
  input_payload text not null,
  output_payload text not null,
  created_at timestamptz not null default now()
);

-- ───────── progress tables (written only by the RPC below) ─────────
create table if not exists public.user_progress (
  user_id uuid primary key references auth.users(id) on delete cascade,
  xp int not null default 0 check (xp >= 0),
  level int generated always as (xp / 1000 + 1) stored,
  streak int not null default 0,
  last_active date,
  updated_at timestamptz not null default now()
);

create table if not exists public.missions (
  id text primary key,
  title text not null,
  detail text not null,
  xp int not null check (xp > 0),
  target int not null default 1 check (target > 0),
  sort int not null default 0
);

create table if not exists public.mission_progress (
  user_id uuid not null references auth.users(id) on delete cascade,
  mission_id text not null references public.missions(id) on delete cascade,
  progress int not null default 0 check (progress >= 0),
  completed_at timestamptz,
  primary key (user_id, mission_id)
);

-- ───────── data-quality constraints ─────────
do $$ begin alter table public.saved_machines add constraint saved_machines_title_len
  check (char_length(title) between 1 and 120); exception when duplicate_object then null; end $$;
do $$ begin alter table public.saved_machines add constraint saved_machines_json_object
  check (jsonb_typeof(definition_json) = 'object' and pg_column_size(definition_json) < 200000); exception when duplicate_object then null; end $$;
do $$ begin alter table public.saved_machines add constraint saved_machines_blank_len
  check (char_length(blank_symbol) = 1); exception when duplicate_object then null; end $$;
do $$ begin alter table public.solver_runs add constraint solver_runs_type
  check (solver_type in ('regex','cfg','conversion')); exception when duplicate_object then null; end $$;
do $$ begin alter table public.solver_runs add constraint solver_runs_size
  check (char_length(input_payload) <= 4000 and char_length(output_payload) <= 20000); exception when duplicate_object then null; end $$;

create index if not exists saved_machines_user_active
  on public.saved_machines (user_id, updated_at desc) where deleted_at is null;
create index if not exists solver_runs_user_recent on public.solver_runs (user_id, id desc);

-- Ensure saved_machines.user_id and solver_runs.user_id reference auth.users(id),
-- in case an earlier v1 schema pointed them at public.users(id).
alter table public.saved_machines drop constraint if exists saved_machines_user_id_fkey;
alter table public.saved_machines add constraint saved_machines_user_id_fkey
  foreign key (user_id) references auth.users(id) on delete cascade;
alter table public.solver_runs drop constraint if exists solver_runs_user_id_fkey;
alter table public.solver_runs add constraint solver_runs_user_id_fkey
  foreign key (user_id) references auth.users(id) on delete cascade;

-- ───────── triggers ─────────
create or replace function public.set_updated_at() returns trigger
language plpgsql as $$ begin new.updated_at = now(); return new; end $$;

drop trigger if exists saved_machines_touch on public.saved_machines;
create trigger saved_machines_touch before update on public.saved_machines
  for each row execute function public.set_updated_at();
drop trigger if exists profiles_touch on public.profiles;
create trigger profiles_touch before update on public.profiles
  for each row execute function public.set_updated_at();

-- Every new auth user gets a profile and a progress row, with no client code involved.
create or replace function public.handle_new_user() returns trigger
language plpgsql security definer set search_path = '' as $$
begin
  insert into public.profiles (id, display_name)
  values (new.id, left(coalesce(new.raw_user_meta_data ->> 'display_name', ''), 60))
  on conflict (id) do nothing;
  insert into public.user_progress (user_id) values (new.id) on conflict do nothing;
  return new;
end $$;

drop trigger if exists on_auth_user_created on auth.users;
create trigger on_auth_user_created after insert on auth.users
  for each row execute function public.handle_new_user();

-- Backfill accounts created before the trigger existed.
insert into public.profiles (id) select id from auth.users on conflict do nothing;
insert into public.user_progress (user_id) select id from auth.users on conflict do nothing;

-- ───────── missions ─────────
insert into public.missions (id, title, detail, xp, target, sort) values
  ('first_run',     'First run',      'Run any machine to acceptance.',            100, 1, 1),
  ('build_own',     'Build your own', 'Save a custom machine with at least 4 rules.',   250, 1, 2),
  ('regex_nfa',     'Regex to NFA',   'Convert 3 regular expressions into automata.',   300, 3, 3),
  ('grammar_check', 'Grammar check',  'Analyze a context-free grammar.',                200, 1, 4)
on conflict (id) do update
  set title = excluded.title, detail = excluded.detail, xp = excluded.xp,
      target = excluded.target, sort = excluded.sort;

-- Clients can't write XP directly (no insert/update policies). They call this instead,
-- so progress is capped, validated against the missions table, and awarded once.
create or replace function public.record_mission_progress(p_mission text, p_amount int default 1)
returns jsonb language plpgsql security definer set search_path = '' as $$
declare
  uid uuid := auth.uid();
  m public.missions%rowtype;
  mp public.mission_progress%rowtype;
  up public.user_progress%rowtype;
  newp int;
begin
  if uid is null then raise exception 'not authenticated' using errcode = '28000'; end if;
  if p_amount is null or p_amount < 1 or p_amount > 10 then raise exception 'invalid amount'; end if;
  select * into m from public.missions where id = p_mission;
  if not found then raise exception 'unknown mission: %', p_mission; end if;

  insert into public.user_progress (user_id) values (uid) on conflict do nothing;
  insert into public.mission_progress (user_id, mission_id) values (uid, p_mission) on conflict do nothing;
  select * into mp from public.mission_progress
    where user_id = uid and mission_id = p_mission for update;

  newp := mp.progress;
  if mp.completed_at is null then
    newp := least(mp.progress + p_amount, m.target);
    update public.mission_progress
      set progress = newp, completed_at = case when newp >= m.target then now() end
      where user_id = uid and mission_id = p_mission;
    if newp >= m.target then
      update public.user_progress set xp = xp + m.xp where user_id = uid;
    end if;
  end if;

  -- Streak counts distinct UTC days with activity.
  update public.user_progress set
    streak = case when last_active = current_date then streak
                  when last_active = current_date - 1 then streak + 1
                  else 1 end,
    last_active = current_date, updated_at = now()
  where user_id = uid returning * into up;

  return jsonb_build_object('mission', p_mission, 'progress', newp,
    'completed', (mp.completed_at is not null or newp >= m.target),
    'xp', up.xp, 'level', up.level, 'streak', up.streak);
end $$;

revoke all on function public.record_mission_progress(text, int) from public, anon;
grant execute on function public.record_mission_progress(text, int) to authenticated;

-- ───────── row level security ─────────
alter table public.profiles         enable row level security;
alter table public.saved_machines   enable row level security;
alter table public.solver_runs      enable row level security;
alter table public.user_progress    enable row level security;
alter table public.missions         enable row level security;
alter table public.mission_progress enable row level security;

-- (select auth.uid()) is evaluated once per query instead of once per row.
drop policy if exists profiles_select_own on public.profiles;
drop policy if exists profiles_insert_own on public.profiles;
drop policy if exists profiles_update_own on public.profiles;
create policy profiles_select_own on public.profiles for select to authenticated
  using ((select auth.uid()) = id);
create policy profiles_update_own on public.profiles for update to authenticated
  using ((select auth.uid()) = id) with check ((select auth.uid()) = id);
-- No insert policy: the signup trigger creates the row.

drop policy if exists machines_all_own on public.saved_machines;
create policy machines_all_own on public.saved_machines for all to authenticated
  using ((select auth.uid()) = user_id) with check ((select auth.uid()) = user_id);

drop policy if exists runs_all_own on public.solver_runs;
create policy runs_all_own on public.solver_runs for all to authenticated
  using ((select auth.uid()) = user_id) with check ((select auth.uid()) = user_id);

drop policy if exists missions_read on public.missions;
create policy missions_read on public.missions for select to authenticated using (true);
drop policy if exists user_progress_read_own on public.user_progress;
create policy user_progress_read_own on public.user_progress for select to authenticated
  using ((select auth.uid()) = user_id);
drop policy if exists mission_progress_read_own on public.mission_progress;
create policy mission_progress_read_own on public.mission_progress for select to authenticated
  using ((select auth.uid()) = user_id);

-- ───────── privileges ─────────
-- Newer Supabase projects do not auto-grant new tables to the API roles, so grant explicitly.
-- Without this every query fails with 42501 "permission denied", before RLS is even checked.
-- RLS policies above still decide which rows each signed-in user can touch.
grant usage on schema public to anon, authenticated;
revoke all on public.profiles, public.saved_machines, public.solver_runs,
              public.user_progress, public.missions, public.mission_progress
  from anon, authenticated;
grant select, insert, update, delete on public.saved_machines to authenticated;
grant select, insert, delete          on public.solver_runs    to authenticated;
grant select, update (display_name)   on public.profiles       to authenticated;
grant select on public.missions, public.user_progress, public.mission_progress to authenticated;

