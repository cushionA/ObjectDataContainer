# Changelog

## [1.2.0]

- `ContainerSetting` の `GenerateGameObjectAccessors = false` で、整数キーを使う型の GameObject 用メソッドを省略できる。既定では従来と同じメソッドを生成する。
- `InitialCapacity` 属性も正の件数を受け付け、生成コンテナが実際の初期確保量を検査する。
- 生成コンテナの初期確保量を `GetRequiredBytes(maxCapacity)` で取得可能にした。既定上限は 64 MiB。3 引数コンストラクターで上限をバイト単位で指定できる。
- 構造体列とエントリの 64 バイト境界、索引用配列、参照スロットを合算する。参照先の実体やランタイムの管理領域は含まない。
- 1 万件の制限と固定長の素数表を撤去し、エントリを列と同じ領域に必要な件数だけ確保する。
- 破棄時にエントリと列を切り離し、その後のハッシュ検索、追加、削除は `ObjectDisposedException` で拒否する。取得済みの参照とビューは破棄前に使い終えること。
- 構造体が 1 種類のときに無効な単要素タプルを生成しない。

## [1.1.0] - 2026-03-25

### Fixed
- FactionRelationContainer.Tick: BackSwap逆順走査の境界外アクセスを修正
- StackableEffectContainer.RemoveOwner: 同上
- ThresholdAccumulatorContainer.RemoveOwner: 同上

## [1.0.0] - 2025-03-25

### Added
- ランタイムコンテナ群（ODC.Runtime）
  - PriorityPoolContainer: 優先度ベースプール（FIFO退去対応）
  - SpatialHashContainer2D / 3D: 空間ハッシュコンテナ
  - RingBufferContainer: リングバッファ
  - CooldownContainer: クールダウン管理
  - TimedDataContainer: 時間制限付きデータ
  - NotifyTimedDataContainer: コールバック付き時間制限データ
  - GroupContainer: グループ管理
  - StateMapContainer: 状態マッピング
  - ComponentCache: コンポーネントキャッシュ
  - SparseSetContainer: 疎密集合（Span連続アクセス）
  - ThresholdAccumulatorContainer: 閾値付き蓄積器
  - WeightedSamplerContainer: Walker's Alias法によるO(1)重み付き抽選
  - BitFlagTableContainer: ハッシュキー × ビットフラグテーブル
  - FixedSlotContainer: エンティティ毎の固定Nスロット
  - FactionRelationContainer: 勢力間関係行列（一時オーバーライド対応）
  - HitDeduplicationContainer: ヒット重複排除（貫通対応）
  - FlagComboLookupContainer: フラグ組み合わせ → エフェクト検索
  - ScoredCandidateBuffer: スコア付き候補バッファ
  - MultiPartySequenceContainer: 複数参加者ステップシーケンス
  - StackableEffectContainer: スタック可能な時限エフェクト
- Source Generator（ODC.Attributes）
  - ContainerSetting属性によるコンテナ自動生成
  - struct型はUnsafeListで一括メモリ管理
  - class型は配列で管理
  - BackSwap削除によるO(1)削除
  - ハッシュテーブルによるO(1)ルックアップ
