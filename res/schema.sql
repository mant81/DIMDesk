-- DIMPage 스키마(V8)와 테이블, 열, 자료형, 글자 수 제한이 같다. 백업을 서로 옮기므로 여기만 따로 바꾸지 않는다
-- 시각은 2026-12-30T08:50:12.123 형식의 UTC 글자(백업에는 고른 타임존의 시각으로 적는다), 참거짓은 0과 1로 저장한다
create table app_user (
  id integer primary key autoincrement,
  login_id varchar(50) not null unique check (length(login_id) <= 50),
  name varchar(100) not null check (length(name) <= 100),
  password varchar(200) not null check (length(password) <= 200),
  role varchar(20) not null check (length(role) <= 20),
  created_at datetime(3) not null,
  enabled boolean not null default true);

create table page (
  id integer primary key autoincrement,
  parent_id bigint,
  space boolean not null default false,
  title varchar(500) not null default '' check (length(title) <= 500),
  kind varchar(30) not null default '페이지' check (length(kind) <= 30),
  content longtext not null,
  board longtext,
  deleted boolean not null default false,
  revision bigint not null default 0,
  created_at datetime(3) not null,
  updated_at datetime(3) not null,
  owner_id bigint,
  sort_order bigint not null default 0,
  author_id bigint,
  restriction varchar(10) check (length(restriction) <= 10),
  edited_by bigint,
  archived boolean not null default false,
  deleted_at datetime(3));
create index ix_page_parent on page (parent_id);

create table page_version (
  id integer primary key autoincrement,
  page_id bigint not null,
  version_no int not null,
  reason varchar(20) not null check (length(reason) <= 20),
  from_no int,
  title varchar(500) not null check (length(title) <= 500),
  content longtext not null,
  board longtext,
  file_ids longtext not null,
  author varchar(100) not null check (length(author) <= 100),
  created_at datetime(3) not null,
  author_id bigint,
  note varchar(200) check (length(note) <= 200),
  co_authors varchar(500) check (length(co_authors) <= 500),
  unique (page_id, version_no));
create index ix_page_version_author on page_version (author_id);

create table attachment (
  id varchar(36) primary key check (length(id) <= 36),
  page_id bigint not null,
  name varchar(300) not null check (length(name) <= 300),
  content_type varchar(200) not null check (length(content_type) <= 200),
  size_bytes bigint not null,
  deleted boolean not null default false,
  created_at datetime(3) not null);
create index ix_attachment_page on attachment (page_id);

create table space_member (
  space_id bigint not null,
  user_id bigint not null,
  role varchar(20) not null check (length(role) <= 20),
  primary key (space_id, user_id));
create table favorite (
  user_id bigint not null,
  page_id bigint not null,
  primary key (user_id, page_id));
create table page_permission (
  page_id bigint not null,
  user_id bigint not null,
  can_edit boolean not null,
  primary key (page_id, user_id));
create table page_label (
  page_id bigint not null,
  name varchar(50) not null check (length(name) <= 50),
  primary key (page_id, name));
create table user_group (
  id integer primary key autoincrement,
  name varchar(100) not null unique check (length(name) <= 100));
create table user_group_member (
  group_id bigint not null,
  user_id bigint not null,
  primary key (group_id, user_id));
create table space_group (
  space_id bigint not null,
  group_id bigint not null,
  role varchar(20) not null check (length(role) <= 20),
  primary key (space_id, group_id));

create table page_comment (
  id integer primary key autoincrement,
  page_id bigint not null,
  parent_id bigint,
  author_id bigint not null,
  content longtext not null,
  quote varchar(500) check (length(quote) <= 500),
  resolved boolean not null default false,
  deleted boolean not null default false,
  created_at datetime(3) not null,
  updated_at datetime(3) not null);
create index ix_page_comment_page on page_comment (page_id);

-- 댓글 하나로 같은 사람에게 두 번 알리지 않는다. comment_id 가 비어 있으면 댓글이 아닌 알림이다
create table notification (
  id integer primary key autoincrement,
  user_id bigint not null,
  actor_id bigint not null,
  page_id bigint not null,
  comment_id bigint,
  type varchar(20) not null check (length(type) <= 20),
  seen boolean not null default false,
  created_at datetime(3) not null,
  version_no int,
  detail varchar(300) check (length(detail) <= 300),
  unique (user_id, comment_id));

create table user_template (
  id integer primary key autoincrement,
  user_id bigint not null,
  title varchar(500) not null check (length(title) <= 500),
  html longtext not null,
  created_at datetime(3) not null);
create index ix_user_template_user on user_template (user_id);
create table template_favorite (
  user_id bigint not null,
  form_id varchar(200) not null check (length(form_id) <= 200),
  primary key (user_id, form_id));
create table page_watch (
  user_id bigint not null,
  page_id bigint not null,
  primary key (user_id, page_id));
create table page_editor (
  page_id bigint not null,
  user_id bigint not null,
  primary key (page_id, user_id));
create table page_reaction (
  page_id bigint not null,
  user_id bigint not null,
  emoji varchar(20) not null check (length(emoji) <= 20),
  primary key (page_id, user_id, emoji));
create table follow (
  user_id bigint not null,
  target_id bigint not null,
  primary key (user_id, target_id));

create table audit_log (
  id integer primary key autoincrement,
  actor varchar(50) not null check (length(actor) <= 50),
  action varchar(50) not null check (length(action) <= 50),
  target varchar(200) not null check (length(target) <= 200),
  before_value varchar(1000) check (length(before_value) <= 1000),
  after_value varchar(1000) check (length(after_value) <= 1000),
  created_at datetime(3) not null);
create index ix_audit_log_created on audit_log (created_at);
create table app_setting (
  name varchar(50) primary key check (length(name) <= 50),
  setting varchar(200) not null check (length(setting) <= 200));
create table api_token (
  id integer primary key autoincrement,
  user_id bigint not null,
  name varchar(100) not null check (length(name) <= 100),
  token_hash varchar(64) not null unique check (length(token_hash) <= 64),
  read_only boolean not null,
  created_at datetime(3) not null,
  expires_at datetime(3),
  last_used_at datetime(3));
create table webhook (
  id integer primary key autoincrement,
  url varchar(1000) not null check (length(url) <= 1000),
  events varchar(200) not null check (length(events) <= 200),
  secret varchar(100) not null check (length(secret) <= 100),
  enabled boolean not null default true,
  created_at datetime(3) not null);
create table webhook_delivery (
  id integer primary key autoincrement,
  webhook_id bigint not null,
  event_id varchar(36) not null check (length(event_id) <= 36),
  event varchar(50) not null check (length(event) <= 50),
  payload longtext not null,
  status varchar(20) not null check (length(status) <= 20),
  attempts int not null default 0,
  next_at datetime(3) not null,
  last_error varchar(300) check (length(last_error) <= 300),
  created_at datetime(3) not null);
create index ix_webhook_delivery_next on webhook_delivery (status, next_at);

insert into page (id, space, title, content, created_at, updated_at, sort_order)
values (1, 1, '개인 페이지', '', strftime('%Y-%m-%dT%H:%M:%f', 'now'), strftime('%Y-%m-%dT%H:%M:%f', 'now'), 1);
